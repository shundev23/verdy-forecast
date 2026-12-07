using System.Text;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;
using VerdyForecast.Infrastructure.Persistence.Rows;
using VerdyForecast.Infrastructure.Storage;

namespace VerdyForecast.Infrastructure.IntegrationTests.Storage;

/// <summary>
/// 取得データの原本の保存（IRawDataStore。Blob は Azurite、記録は SQL Server。作業指示書 4-2a）。取得元の名前はテストごとに変え、
/// 記録の数は、同じテストの前と後の差で確かめる（testing.md）。
/// </summary>
public class RawDataStoreTests(TestDatabase database, AzuriteStorage storage) : IClassFixture<TestDatabase>
{
    // 1日の最後の100ns（UTC の日付で名前を付けることを、日付の境目で確かめる）
    private static readonly DateTimeOffset _fetchedAt = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero).AddDays(1).AddTicks(-1);

    // "abc" の SHA-256（FIPS 180-2 の例）
    private const string AbcSha256 = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SaveAsync_StoresTheBytesAndRecordsTheLocationAndSha256()
    {
        // 形式がおかしい中身（JSON でない）も、受け取ったまま残す
        var document = Document(TestData.NewSource(), "fetch-1", "abc"u8.ToArray(), "application/json; charset=utf-8");

        var record = await SaveAsync(document);

        var location = $"raw/{document.Source}/2026/12/07/fetch-1.json";
        record.ShouldBe(new RawDataRecord(document.Source, location, AbcSha256, _fetchedAt));
        record.FetchedAt.ShouldBeExactly(_fetchedAt, nameof(RawDataRecord.FetchedAt));
        var blob = await storage.RawContainer.GetBlobClient($"{document.Source}/2026/12/07/fetch-1.json").DownloadContentAsync(Ct);
        blob.Value.Content.ToArray().ShouldBe("abc"u8.ToArray());
        blob.Value.Details.ContentType.ShouldBe("application/json; charset=utf-8");

        var row = (await RowsAsync(document.Source)).ShouldHaveSingleItem();
        (row.Source, row.Location, row.Sha256, row.Length, row.ContentType)
            .ShouldBe((document.Source, location, AbcSha256, 3L, "application/json; charset=utf-8"));
        row.FetchedAt.ShouldBeExactly(_fetchedAt, nameof(RawDataRecordRow.FetchedAt));
    }

    [Fact]
    public async Task SaveAsync_JapaneseJson_KeepsTheUtf8BytesAsTheyCame()
    {
        // 受け取ったバイトをそのまま残す（文字列に直して書き直さない）。BOM 付きの UTF-8 も、BOM ごと残す
        byte[] content = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("{\"team\":\"東京ヴェルディ\"}")];
        var document = Document(TestData.NewSource(), "fetch-1", content);

        var record = await SaveAsync(document);

        record.Sha256.ShouldBe(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content)));
        (await DownloadAsync(record.Location)).ShouldBe(content);
    }

    [Fact]
    public async Task SaveAsync_BytesThatAreNotUtf8_AreKeptAsTheyCame()
    {
        // 取得元が UTF-8 でない中身を返しても、文字に直さずにそのまま残す（Shift_JIS の「東京」と、UTF-8 にない 0xFF）
        byte[] content = [0x93, 0x8C, 0x8B, 0x9E, 0xFF];
        var document = Document(TestData.NewSource(), "fetch-1", content);

        var record = await SaveAsync(document);

        (await DownloadAsync(record.Location)).ShouldBe(content);
        (await RowsAsync(document.Source)).ShouldHaveSingleItem().Length.ShouldBe(5L);
    }

    [Fact]
    public async Task SaveAsync_EmptyContent_IsStoredWithTheSha256OfNothing()
    {
        var document = Document(TestData.NewSource(), "fetch-1", []);

        var record = await SaveAsync(document);

        record.Sha256.ShouldBe("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
        (await DownloadAsync(record.Location)).ShouldBeEmpty();
        (await RowsAsync(document.Source)).ShouldHaveSingleItem().Length.ShouldBe(0L);
    }

    [Theory]
    [InlineData("2026-12-31T23:59:59.9999999+00:00", "2026/12/31")]
    [InlineData("2027-01-01T00:00:00.0000000+00:00", "2027/01/01")]
    [InlineData("2027-02-03T04:05:06.0000000+00:00", "2027/02/03")]
    public async Task SaveAsync_NamesTheBlobByTheUtcDateOfTheFetch(string fetchedAt, string datePath)
    {
        var at = DateTimeOffset.Parse(fetchedAt, System.Globalization.CultureInfo.InvariantCulture);
        var document = Document(TestData.NewSource(), "fetch-1", "{}"u8.ToArray()) with { FetchedAt = at };

        var record = await SaveAsync(document);

        record.Location.ShouldBe($"raw/{document.Source}/{datePath}/fetch-1.json");
    }

    [Fact]
    public async Task SaveAsync_LongestNamesAndAllAllowedCharacters_AreAccepted()
    {
        // 取得元は50文字、取得の ID は100文字まで。英数字で始まり、英数字と - _ . だけ
        var source = TestData.NewSource() + "-A_b.9";
        source += new string('x', 50 - source.Length);
        var fetchId = "Z9-_." + new string('y', 95);

        var record = await SaveAsync(Document(source, fetchId, "{}"u8.ToArray(), "Application/JSON"));

        record.Location.ShouldBe($"raw/{source}/2026/12/07/{fetchId}.json");
        (await RowsAsync(source)).ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("")]
    [InlineData(".hidden")]
    [InlineData("-x")]
    [InlineData("_x")]
    [InlineData("x.")]
    [InlineData("x-")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a b")]
    [InlineData("a?b")]
    [InlineData("a%2Fb")]
    [InlineData("ａ")]
    [InlineData("é")]
    public async Task SaveAsync_UnsafeSourceOrFetchId_ThrowsBeforeWritingAnything(string value)
    {
        var source = TestData.NewSource();
        var before = await RecordCountAsync();

        foreach (var document in new[]
        {
            Document(value, "fetch-1", "{}"u8.ToArray()),
            Document(source, value, "{}"u8.ToArray()),
        })
        {
            (await Should.ThrowAsync<ArgumentException>(() => SaveAsync(document))).ParamName.ShouldBe("document");
        }

        (await RecordCountAsync()).ShouldBe(before);
        (await BlobNamesAsync(source)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveAsync_SourceOrFetchIdOneCharacterTooLong_Throws()
    {
        var source = TestData.NewSource();
        var longSource = source + new string('x', 51 - source.Length);

        (await Should.ThrowAsync<ArgumentException>(() => SaveAsync(Document(longSource, "fetch-1", "{}"u8.ToArray())))).ParamName.ShouldBe("document");
        (await Should.ThrowAsync<ArgumentException>(() => SaveAsync(Document(source, new string('y', 101), "{}"u8.ToArray())))).ParamName.ShouldBe("document");
        (await RowsAsync(longSource)).ShouldBeEmpty();
        (await BlobNamesAsync(source)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveAsync_FetchedAtNotUtc_ThrowsBeforeWritingAnything()
    {
        // 日本時間の 2026-12-08 08:59 は、UTC では 2026-12-07 23:59（日付がずれるので、UTC でないものは受け付けない）
        var source = TestData.NewSource();
        var document = Document(source, "fetch-1", "{}"u8.ToArray()) with { FetchedAt = _fetchedAt.ToOffset(TimeSpan.FromHours(9)) };

        (await Should.ThrowAsync<ArgumentException>(() => SaveAsync(document))).ParamName.ShouldBe("document");

        (await RowsAsync(source)).ShouldBeEmpty();
        (await BlobNamesAsync(source)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("text/html")]
    [InlineData("application/jsonx")]
    [InlineData("application/xml")]
    [InlineData("json")]
    public async Task SaveAsync_ContentTypeOtherThanJson_ThrowsBeforeWritingAnything(string contentType)
    {
        var source = TestData.NewSource();

        (await Should.ThrowAsync<ArgumentException>(() => SaveAsync(Document(source, "fetch-1", "{}"u8.ToArray(), contentType))))
            .ParamName.ShouldBe("document");

        (await RowsAsync(source)).ShouldBeEmpty();
        (await BlobNamesAsync(source)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveAsync_ContentTypeLongerThanTheColumn_ThrowsBeforeWritingAnything()
    {
        // 列は100文字まで（application/json に、パラメーターを足して101文字にする）
        var source = TestData.NewSource();
        var contentType = "application/json; x=" + new string('a', 101 - "application/json; x=".Length);
        var fits = contentType[..100];

        (await Should.ThrowAsync<ArgumentException>(() => SaveAsync(Document(source, "fetch-1", "{}"u8.ToArray(), contentType))))
            .ParamName.ShouldBe("document");
        (await RowsAsync(source)).ShouldBeEmpty();

        (await SaveAsync(Document(source, "fetch-2", "{}"u8.ToArray(), fits))).Location.ShouldEndWith("/fetch-2.json");
    }

    [Fact]
    public async Task SaveAsync_SameDocumentTwice_SecondFailsOnTheLocationIndexAndKeepsOneRecord()
    {
        // 同じ原本の2回目は、Blob は同じ中身なので書かずに進み、記録が場所の一意の索引でぶつかる（プログラムの誤りとして 500）
        var document = Document(TestData.NewSource(), "fetch-1", "abc"u8.ToArray());
        var record = await SaveAsync(document);

        var exception = await Should.ThrowAsync<DbUpdateException>(() => SaveAsync(document));

        var sql = exception.InnerException.ShouldBeOfType<SqlException>();
        (sql.Number, sql.Errors[0].Message.Contains("'IX_RawDataRecords_Location'", StringComparison.Ordinal)).ShouldBe((2601, true));
        (await RowsAsync(document.Source)).ShouldHaveSingleItem();
        (await DownloadAsync(record.Location)).ShouldBe("abc"u8.ToArray());
    }

    [Fact]
    public async Task SaveAsync_FetchIdsDifferingOnlyInCase_AreTwoBlobsAndTwoRecords()
    {
        // Blob の名前は大文字と小文字を区別するので、記録の場所の一意の索引も区別する（BIN2）
        var source = TestData.NewSource();

        await SaveAsync(Document(source, "fetch-a", "abc"u8.ToArray()));
        await SaveAsync(Document(source, "FETCH-A", "abd"u8.ToArray()));

        (await RowsAsync(source)).Select(r => r.Location).Order(StringComparer.Ordinal)
            .ShouldBe([$"raw/{source}/2026/12/07/FETCH-A.json", $"raw/{source}/2026/12/07/fetch-a.json"]);
        (await DownloadAsync($"raw/{source}/2026/12/07/FETCH-A.json")).ShouldBe("abd"u8.ToArray());
        (await DownloadAsync($"raw/{source}/2026/12/07/fetch-a.json")).ShouldBe("abc"u8.ToArray());
    }

    [Fact]
    public async Task SaveAsync_BlobAlreadyThereWithTheSameBytes_RecordsWithoutRewritingTheBlob()
    {
        // Blob への書き込みのやり直しで、前の書き込みが届いていたとき（応答だけが失われた）
        var document = Document(TestData.NewSource(), "fetch-1", "abc"u8.ToArray());
        var blob = storage.RawContainer.GetBlobClient($"{document.Source}/2026/12/07/fetch-1.json");
        var written = await blob.UploadAsync(BinaryData.FromBytes(document.Content), Ct);

        var record = await SaveAsync(document);

        record.Sha256.ShouldBe(AbcSha256);
        (await blob.GetPropertiesAsync(cancellationToken: Ct)).Value.ETag.ShouldBe(written.Value.ETag);
        (await RowsAsync(document.Source)).ShouldHaveSingleItem().Location.ShouldBe(record.Location);
    }

    [Fact]
    public async Task SaveAsync_BlobAlreadyThereWithOtherBytes_ThrowsAndKeepsTheBlob()
    {
        // 取得の ID が重なった（取得元の実装の誤り）。上書きせず、記録もしない
        var document = Document(TestData.NewSource(), "fetch-1", "abc"u8.ToArray());
        var blob = storage.RawContainer.GetBlobClient($"{document.Source}/2026/12/07/fetch-1.json");
        var written = await blob.UploadAsync(BinaryData.FromBytes("abd"u8.ToArray()), Ct);

        await Should.ThrowAsync<InvalidOperationException>(() => SaveAsync(document));

        var properties = (await blob.GetPropertiesAsync(cancellationToken: Ct)).Value;
        properties.ETag.ShouldBe(written.Value.ETag);
        (await DownloadAsync("raw/" + blob.Name)).ShouldBe("abd"u8.ToArray());
        (await RowsAsync(document.Source)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveAsync_CancelledRightAfterTheBlobIsWritten_StillRecords()
    {
        // Blob に書いた直後に取り消された（Functions が止まるときなど）。記録のない Blob を残さない
        var document = Document(TestData.NewSource(), "fetch-1", "abc"u8.ToArray());
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var scope = database.CreateScope();
        var store = new BlobRawDataStore(
            new CancelAfterUploadContainer(storage.RawContainer, cancellation),
            scope.ServiceProvider.GetRequiredService<IDbContextFactory<VerdyForecastDbContext>>());

        var record = await store.SaveAsync(document, cancellation.Token);

        cancellation.IsCancellationRequested.ShouldBeTrue();
        record.Sha256.ShouldBe(AbcSha256);
        (await RowsAsync(document.Source)).ShouldHaveSingleItem().Location.ShouldBe(record.Location);
        (await DownloadAsync(record.Location)).ShouldBe("abc"u8.ToArray());
    }

    [Fact]
    public async Task SaveAsync_DoesNotSavePendingRepositoryChanges()
    {
        // 取り込みの途中で原本を保存しても、リポジトリの保存待ちの変更は一緒に保存されない（取り込みが失敗したら、変更は残らない）
        var source = TestData.NewSource();
        var teamId = new ExternalId(source, "team-1");
        await using (var scope = database.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ITeamRepository>().AddAsync(Team.Create(TestData.NameOf("チーム1")), teamId, Ct);
            await scope.ServiceProvider.GetRequiredService<IRawDataStore>().SaveAsync(Document(source, "fetch-1", "{}"u8.ToArray()), Ct);
        }

        await using var other = database.CreateScope();
        (await other.ServiceProvider.GetRequiredService<ITeamRepository>().FindByExternalIdAsync(teamId, Ct)).ShouldBeNull();
        (await RowsAsync(source)).ShouldHaveSingleItem();
    }

    private static RawDocument Document(string source, string fetchId, byte[] content, string contentType = "application/json") =>
        new(source, fetchId, _fetchedAt, contentType, content);

    private async Task<RawDataRecord> SaveAsync(RawDocument document)
    {
        await using var scope = database.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IRawDataStore>().SaveAsync(document, Ct);
    }

    private async Task<List<RawDataRecordRow>> RowsAsync(string source)
    {
        await using var scope = database.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().RawDataRecords.AsNoTracking()
            .Where(r => r.Source == source)
            .ToListAsync(Ct);
    }

    private async Task<int> RecordCountAsync()
    {
        await using var scope = database.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().RawDataRecords.CountAsync(Ct);
    }

    // 場所（raw/...）の Blob の中身
    private async Task<byte[]> DownloadAsync(string location)
    {
        location.ShouldStartWith("raw/");
        var blob = await storage.RawContainer.GetBlobClient(location["raw/".Length..]).DownloadContentAsync(Ct);
        return blob.Value.Content.ToArray();
    }

    // その取得元の名前で始まる Blob の名前
    private async Task<List<string>> BlobNamesAsync(string source)
    {
        var names = new List<string>();
        await foreach (var item in storage.RawContainer.GetBlobsAsync(new GetBlobsOptions { Prefix = source }, Ct))
        {
            names.Add(item.Name);
        }

        return names;
    }

    // Blob に書いた直後に取り消すコンテナ（原本の保存が呼ぶ、書き込みだけを本物に渡す）
    private sealed class CancelAfterUploadContainer(BlobContainerClient inner, CancellationTokenSource cancellation) : BlobContainerClient()
    {
        public override BlobClient GetBlobClient(string blobName) => new CancelAfterUploadBlob(inner.GetBlobClient(blobName), cancellation);
    }

    private sealed class CancelAfterUploadBlob(BlobClient inner, CancellationTokenSource cancellation) : BlobClient()
    {
        public override async Task<Response<BlobContentInfo>> UploadAsync(
            BinaryData content,
            BlobUploadOptions options,
            CancellationToken cancellationToken = default)
        {
            var response = await inner.UploadAsync(content, options, cancellationToken);
            await cancellation.CancelAsync();
            return response;
        }
    }
}
