using System.Globalization;
using System.Security.Cryptography;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Infrastructure.Persistence;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Storage;

/// <summary>
/// 学習用のスナップショットを、表ごとの CSV（<see cref="SnapshotCsv"/>）にして Blob の snapshots コンテナに保存し、ファイルごとの場所と SHA-256 と
/// 行の数を SnapshotRecords に記録する（作業指示書 4-2b。4-7 で、モデルの学習に使ったデータを、記録からたどれるように）。
/// <list type="bullet">
/// <item>名前は {書き出しの名前}/{表の名前}.csv。書き出しの名前は、書き出した日時の UTC を yyyyMMddTHHmmssfffZ の形にしたもの
/// （書き出した日時が UTC でなければ、プログラムの誤りとして例外）。</item>
/// <item>上書きしない（<see cref="BlobUpload"/>。同じ名前のファイルがあり、中身が同じなら、書かずに進む。中身が違えば例外）。</item>
/// <item>全部の表を作ってから書く（定義されていない値などのプログラムの誤りでは、何も書かない）。全部のファイルを書いてから、記録を、工場で作る
/// 別の DbContext ですぐに保存する（リポジトリの保存待ちの変更は、一緒に保存しない）。全部のファイルを書いたあとは、取り消されても記録を保存する。
/// 途中で止まったときは記録しない（記録のないファイルが残ることがある。記録にあるものだけが、そろった書き出し）。</item>
/// </list>
/// コンテナは作らない（本番は Bicep で作る。8-1）。
/// </summary>
internal sealed class BlobSnapshotStore(BlobContainerClient container, IDbContextFactory<VerdyForecastDbContext> contexts) : ISnapshotStore
{
    /// <summary>スナップショットのコンテナの名前。</summary>
    public const string ContainerName = "snapshots";

    /// <summary>ファイルの中身の形式。</summary>
    public const string ContentType = "text/csv; charset=utf-8";

    public async Task<SnapshotRecord> SaveAsync(Snapshot snapshot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CreatedAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("書き出した日時は UTC にしてください。", nameof(snapshot));
        }

        var name = snapshot.CreatedAt.UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);
        var tables = SnapshotCsv.Write(snapshot);

        var rows = new List<SnapshotRecordRow>();
        foreach (var table in tables)
        {
            var blobName = name + "/" + table.Table + ".csv";
            var location = ContainerName + "/" + blobName;
            await BlobUpload.UploadIfAbsentAsync(
                container,
                blobName,
                table.Content,
                ContentType,
                "同じ名前のスナップショットのファイルが、違う中身ですでにあります: " + location,
                cancellationToken);
            rows.Add(new SnapshotRecordRow
            {
                Name = name,
                Location = location,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(table.Content)),
                Length = table.Content.Length,
                Rows = table.Rows,
                CreatedAt = snapshot.CreatedAt,
            });
        }

        // 全部のファイルを書いたあとは、取り消されても記録を保存する（そろった書き出しを、記録のないままにしないため）
        await using var db = await contexts.CreateDbContextAsync(CancellationToken.None);
        await db.SnapshotRecords.AddRangeAsync(rows, CancellationToken.None);
        await db.SaveChangesAsync(CancellationToken.None);
        return new SnapshotRecord(name, snapshot.CreatedAt, [.. rows.Select(r => new SnapshotFile(r.Location, r.Sha256, r.Rows))]);
    }
}
