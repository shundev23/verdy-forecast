using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Infrastructure.Persistence;
using VerdyForecast.Infrastructure.Persistence.Configurations;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Storage;

/// <summary>
/// 取得データの原本を Blob の raw コンテナに保存し、場所と SHA-256 を RawDataRecords に記録する（作業指示書 4-2a。security.md の A08）。
/// <list type="bullet">
/// <item>名前は {取得元}/{yyyy}/{MM}/{dd}/{取得の ID}.json（日付は取得した日時の UTC の日付）。取得元と取得の ID は、英数字で始まって
/// 英数字で終わり、英数字と - _ . だけ（名前を外からの値で崩さないため。末尾の . は、名前のまとまりの終わりに置かない。違えばプログラムの誤りとして例外）。</item>
/// <item>上書きしない（同じ名前の Blob がないときだけ書く）。同じ名前の Blob があり、中身が同じなら、書かずに記録へ進む（Blob への書き込みの
/// やり直しで、前の書き込みが届いていたとき）。中身が違えば例外。</item>
/// <item>Blob に書いてから、記録を、工場で作る別の DbContext ですぐに保存する（取り込みの成否にかかわらず残すため。リポジトリの保存待ちの
/// 変更は、一緒に保存しない）。Blob に書いたあとは、取り消されても記録を保存する（記録のない Blob を残さないため。取得を試した記録と同じ）。
/// 記録が二重になるとき（同じ原本を2回保存したとき）は、場所の一意の索引で例外になる。</item>
/// </list>
/// コンテナは作らない（本番は Bicep で作る。8-1）。
/// </summary>
internal sealed class BlobRawDataStore(BlobContainerClient container, IDbContextFactory<VerdyForecastDbContext> contexts) : IRawDataStore
{
    /// <summary>原本のコンテナの名前。</summary>
    public const string ContainerName = "raw";

    /// <summary>取得の ID の長さの上限。</summary>
    public const int FetchIdMaxLength = 100;

    // 中身の形式と、名前の拡張子（足すときは、作業指示書と一緒に足す）
    private static readonly Dictionary<string, string> _extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/json"] = "json",
    };

    public async Task<RawDataRecord> SaveAsync(RawDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var blobName = BlobNameFor(document);
        var location = ContainerName + "/" + blobName;
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(document.Content.Span));

        await UploadIfAbsentAsync(blobName, document, cancellationToken);

        // Blob に書いたあとは、取り消されても記録を保存する（記録のない Blob を残さないため）
        await using var db = await contexts.CreateDbContextAsync(CancellationToken.None);
        await db.RawDataRecords.AddAsync(
            new RawDataRecordRow
            {
                Source = document.Source,
                Location = location,
                Sha256 = sha256,
                Length = document.Content.Length,
                ContentType = document.ContentType,
                FetchedAt = document.FetchedAt,
            },
            CancellationToken.None);
        await db.SaveChangesAsync(CancellationToken.None);
        return new RawDataRecord(document.Source, location, sha256, document.FetchedAt);
    }

    // プログラムの誤り（取得元の実装の誤り）は、何も書く前に例外にする
    private static string BlobNameFor(RawDocument document)
    {
        if (!IsSafeName(document.Source, ExternalIdColumns.SourceMaxLength))
        {
            throw new ArgumentException("取得元の名前は、英数字で始まって英数字で終わり、英数字と - _ . だけの50文字以内にしてください。", nameof(document));
        }

        if (!IsSafeName(document.FetchId, FetchIdMaxLength))
        {
            throw new ArgumentException("取得の ID は、英数字で始まって英数字で終わり、英数字と - _ . だけの100文字以内にしてください。", nameof(document));
        }

        if (document.FetchedAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("取得した日時は UTC にしてください。", nameof(document));
        }

        if (document.ContentType is null
            || document.ContentType.Length > RawDataRecordConfiguration.ContentTypeMaxLength
            || !MediaTypeHeaderValue.TryParse(document.ContentType, out var mediaType)
            || mediaType.MediaType is null
            || !_extensions.TryGetValue(mediaType.MediaType, out var extension))
        {
            throw new ArgumentException("原本の中身の形式は application/json にしてください（100文字以内）。", nameof(document));
        }

        var date = document.FetchedAt.UtcDateTime.ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture);
        return $"{document.Source}/{date}/{document.FetchId}.{extension}";
    }

    private static bool IsSafeName(string? value, int maxLength) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= maxLength
        && char.IsAsciiLetterOrDigit(value[0])
        && char.IsAsciiLetterOrDigit(value[^1])
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private async Task UploadIfAbsentAsync(string blobName, RawDocument document, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(blobName);
        var options = new BlobUploadOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
            HttpHeaders = new BlobHttpHeaders { ContentType = document.ContentType },
        };
        try
        {
            await blob.UploadAsync(BinaryData.FromBytes(document.Content), options, cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == BlobErrorCode.BlobAlreadyExists)
        {
            // 前の書き込みが届いていたとき（やり直し）だけ、書かずに進む。違う中身なら上書きせずに止める
            var existing = await blob.DownloadContentAsync(cancellationToken);
            if (!existing.Value.Content.ToMemory().Span.SequenceEqual(document.Content.Span))
            {
                throw new InvalidOperationException(
                    "同じ名前の原本が、違う中身ですでにあります（取得の ID の重なり。取得元の実装の誤り）: " + ContainerName + "/" + blobName,
                    exception);
            }
        }
    }
}
