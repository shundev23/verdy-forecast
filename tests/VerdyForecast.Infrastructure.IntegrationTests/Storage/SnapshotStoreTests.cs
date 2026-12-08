using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;
using VerdyForecast.Infrastructure.Persistence.Rows;
using VerdyForecast.Infrastructure.Storage;

namespace VerdyForecast.Infrastructure.IntegrationTests.Storage;

/// <summary>
/// 学習用のスナップショットの保存（ISnapshotStore。Blob は Azurite、記録は SQL Server。作業指示書 4-2b）。CSV の中身は、1文字ずつの期待値で
/// 確かめる（analysis/ の Python が読む約束なので）。書き出した日時は、ほかのクラスと重ならない 2031〜2032 年を使い、テストごとに1秒ずつずらす。
/// </summary>
public class SnapshotStoreTests(TestDatabase database, AzuriteStorage storage) : IClassFixture<TestDatabase>
{
    // 書き出しの名前は、ミリ秒まで（100ns の端数は切り捨てる）
    private static readonly DateTimeOffset _firstCreatedAt = new DateTimeOffset(2031, 1, 2, 3, 4, 5, TimeSpan.Zero).AddTicks(1239999);

    private static readonly DateTimeOffset _forecastCreatedAt = new DateTimeOffset(2026, 12, 4, 5, 0, 0, TimeSpan.Zero).AddTicks(1);

    private static readonly string[] _tables =
    [
        "matches",
        "model_forecasts",
        "model_score_probabilities",
        "my_predictions",
        "evaluations",
        "player_reviews",
        "review_tags",
        "match_stats",
    ];

    private static int _sequence;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SaveAsync_WritesEachTableAsCsvAndRecordsTheFiles()
    {
        var snapshot = FullSnapshot(NewCreatedAt());
        var name = NameOf(snapshot.CreatedAt);
        var forecast = snapshot.Forecasts[0].Forecast;
        var burnIn = snapshot.Forecasts[1].Forecast;

        var record = await SaveAsync(snapshot);

        (await LinesAsync(record, "matches")).ShouldBe(
        [
            "match_id,season,kickoff_utc,home_team_id,home_team,away_team_id,away_team,home_goals,away_goals,was_suspended,verdy_side",
            "1,2026-27,2026-12-05T05:00:00.1234567Z,10,東京ヴェルディ,20,\"相手, FC\",2,1,false,home",
            "2,2026-27,2026-12-12T05:00:00.0000000Z,30,A,10,東京ヴェルディ,0,0,true,away",
            "3,2025,2025-05-10T05:00:00.0000000Z,20,\"相手, FC\",30,A,1,3,false,",
        ]);

        // 前提: 最も起こりやすいスコアは 1-0。ホームの Elo（ModelData の 1523.4567890123457）は、同じ double のいちばん短い形の 1523.4567890123458 になる
        forecast.MostLikelyScore.ShouldBe(Score.Create(1, 0).Value);
        var forecastLines = await LinesAsync(record, "model_forecasts");
        forecastLines.ShouldBe(
        [
            "match_id,model_version,created_at_utc,data_as_of_utc,elo_start_season,burn_in,home_rating_before,away_rating_before,"
                + "home_expected_goals,away_expected_goals,home_win,draw,away_win,most_likely_home_goals,most_likely_away_goals",
            "1,v1,2026-12-04T05:00:00.0000001Z,2026-12-04T03:59:59.9999998Z,2025,false,1523.4567890123458,1488.2500000000002,1.7,0.8,"
                + $"{R(forecast.Outcomes.HomeWin)},{R(forecast.Outcomes.Draw)},{R(forecast.Outcomes.AwayWin)},1,0",
            "2,v1,2026-12-11T05:00:00.0000000Z,2026-12-11T03:59:59.9999997Z,2025,true,1500,1500.5,1.25,1.5,"
                + $"{R(burnIn.Outcomes.HomeWin)},{R(burnIn.Outcomes.Draw)},{R(burnIn.Outcomes.AwayWin)},{Int(burnIn.MostLikelyScore.Home)},{Int(burnIn.MostLikelyScore.Away)}",
        ]);
        var outcomeCells = forecastLines[1].Split(',')[10..13];
        outcomeCells.Select(ParseBits).ShouldBe(new[] { forecast.Outcomes.HomeWin, forecast.Outcomes.Draw, forecast.Outcomes.AwayWin }.Select(BitConverter.DoubleToInt64Bits));

        // スコアの分布は、予想ごとに 121 行（試合の順、ホームの得点、アウェイの得点の順）。確率は、読み戻すと同じビットになる
        var probabilityLines = await LinesAsync(record, "model_score_probabilities");
        probabilityLines[0].ShouldBe("match_id,home_goals,away_goals,probability");
        probabilityLines[1..].Select(line => line.Split(',')).Select(cells => (cells[0], cells[1], cells[2], ParseBits(cells[3])))
            .ShouldBe(new[] { ("1", forecast), ("2", burnIn) }.SelectMany(f => f.Item2.Distribution.All
                .Select(p => (f.Item1, Int(p.Score.Home), Int(p.Score.Away), BitConverter.DoubleToInt64Bits(p.Probability)))));

        (await LinesAsync(record, "my_predictions")).ShouldBe(
        [
            "match_id,version,choice,verdy_goals,opponent_goals,entered_win,entered_draw,entered_loss,evaluation_win,evaluation_draw,evaluation_loss,"
                + "evaluation_source,updated_at_utc,entered_at_utc,model_revealed_at_utc",
            "1,before_model_reveal,win,2,1,,,,60,25,15,converted_by_rule_v1,2026-12-02T11:30:00.5000000Z,2026-12-01T10:00:00.0000000Z,2026-12-03T12:00:00.0000009Z",
            "1,final,draw,1,1,35,40,25,35,40,25,entered,2026-12-04T13:00:00.0000000Z,2026-12-01T10:00:00.0000000Z,2026-12-03T12:00:00.0000009Z",
            "2,final,loss,0,2,,,,15,25,60,converted_by_rule_v1,2026-12-08T00:00:00.0000000Z,2026-12-08T00:00:00.0000000Z,",
        ]);

        // 小数は、元の値に戻せるいちばん短い形（指数の形も含む）
        (await LinesAsync(record, "evaluations")).ShouldBe(
        [
            "match_id,subject,rps,brier,log_loss,hit,exact_score,goal_difference,model_version,forecast_created_at_utc,forecast_data_as_of_utc",
            "1,model,0.30000000000000004,0.14285714285714285,1E-07,true,true,false,v1,2026-12-04T05:00:00.0000001Z,2026-12-04T03:59:59.9999998Z",
            "1,my_prediction_before_reveal,0.5,0.25,2,false,false,true,,,",
            "1,my_prediction_final,0,1,0.6931471805599453,true,true,true,,,",
            "1,uniform_baseline,0.2222222222222222,0.6666666666666666,1.0986122886681098,false,,,,,",
            "1,league_frequency_baseline,123456789.125,0.001,0.0001,true,,,,,",
        ]);

        // 採点と走行距離は、入れた桁のまま（7.0 と 110.500）
        (await LinesAsync(record, "player_reviews")).ShouldBe(
        [
            "match_id,player_id,player_name,position,minutes,goals,assists,yellow_cards,sent_off,own_goals,reference_rating,final_rating,mvp",
            "1,5,\"選手 \"\"10番\"\"\",forward,90,2,1,0,false,0,6.5,7.0,manual",
            "1,6,GK,goalkeeper,90,0,0,0,false,0,5.5,,",
            "1,7,DF,defender,70,0,0,2,true,1,,,",
            "2,8,MF,midfielder,120,0,3,1,false,0,,10.0,auto",
        ]);

        (await LinesAsync(record, "review_tags")).ShouldBe(
        [
            "match_id,tag_id,tag_name,tag_kind,source",
            "1,3,前からの守備,good,suggested",
            "1,4,'=セットプレーの失点,bad,manual",
        ]);

        (await LinesAsync(record, "match_stats")).ShouldBe(
        [
            "match_id,team,possession_percent,shots,shots_on_target,corner_kicks,distance_km,sprints",
            "1,verdy,55,12,5,6,110.500,150",
            "1,opponent,,8,,2,,",
        ]);

        // 記録: ファイルごとに1行（表の順）。SHA-256 と大きさは、保存した中身のもの
        record.Name.ShouldBe(name);
        record.CreatedAt.ShouldBe(snapshot.CreatedAt);
        record.Files.Select(f => f.Location).ShouldBe(_tables.Select(t => $"snapshots/{name}/{t}.csv"));
        record.Files.Select(f => f.Rows).ShouldBe([3, 2, 242, 3, 5, 4, 2, 2]);
        var rows = await RowsAsync(name);
        rows.Select(r => new SnapshotFile(r.Location, r.Sha256, r.Rows)).ShouldBe(record.Files);
        foreach (var row in rows)
        {
            var content = await DownloadAsync(row.Location);
            (row.Name, row.Sha256, row.Length).ShouldBe((name, Convert.ToHexStringLower(SHA256.HashData(content)), (long)content.Length));
            row.CreatedAt.ShouldBeExactly(snapshot.CreatedAt, nameof(SnapshotRecordRow.CreatedAt));

            // UTF-8 で、BOM を付けない。行の終わりは CRLF
            content.AsSpan().StartsWith("match_id,"u8).ShouldBeTrue(row.Location);
            Encoding.UTF8.GetString(content).ShouldEndWith("\r\n");
            (await storage.SnapshotContainer.GetBlobClient(row.Location["snapshots/".Length..]).GetPropertiesAsync(cancellationToken: Ct))
                .Value.ContentType.ShouldBe("text/csv; charset=utf-8");
        }

        (await BlobNamesAsync(name)).Count.ShouldBe(_tables.Length);
    }

    [Fact]
    public async Task SaveAsync_JapaneseText_IsWrittenAsUtf8()
    {
        var record = await SaveAsync(FullSnapshot(NewCreatedAt()));

        var content = await DownloadAsync(record.Files.Single(f => f.Location.EndsWith("/review_tags.csv", StringComparison.Ordinal)).Location);

        content.ShouldBe(Encoding.UTF8.GetBytes("match_id,tag_id,tag_name,tag_kind,source\r\n1,3,前からの守備,good,suggested\r\n1,4,'=セットプレーの失点,bad,manual\r\n"));
    }

    [Fact]
    public async Task SaveAsync_EmptySnapshot_WritesTheHeadersOfEveryTable()
    {
        var snapshot = new Snapshot(NewCreatedAt(), [], [], [], [], [], [], []);

        var record = await SaveAsync(snapshot);

        record.Files.Select(f => f.Rows).ShouldAllBe(rows => rows == 0);
        (await LinesAsync(record, "matches")).ShouldHaveSingleItem().ShouldStartWith("match_id,season,");
        (await LinesAsync(record, "match_stats")).ShouldHaveSingleItem().ShouldStartWith("match_id,team,");
        (await RowsAsync(record.Name)).Count.ShouldBe(_tables.Length);
    }

    [Theory]
    [InlineData("2032-12-31T23:59:59.9999999+00:00", "20321231T235959999Z")]
    [InlineData("2032-01-02T03:04:05.0000000+00:00", "20320102T030405000Z")]
    public async Task SaveAsync_NamesTheSnapshotByTheUtcTimeInMilliseconds(string createdAt, string name)
    {
        var at = DateTimeOffset.Parse(createdAt, CultureInfo.InvariantCulture);

        var record = await SaveAsync(new Snapshot(at, [], [], [], [], [], [], []));

        record.Name.ShouldBe(name);
        record.Files[0].Location.ShouldBe($"snapshots/{name}/matches.csv");
    }

    [Theory]
    [InlineData("東京ヴェルディ", "東京ヴェルディ")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    [InlineData("a\r\nb", "\"a\r\nb\"")]
    [InlineData("a\nb", "\"a\nb\"")]
    [InlineData("a\rb", "\"a\rb\"")]
    [InlineData("=1+2", "'=1+2")]
    [InlineData("+81", "'+81")]
    [InlineData("-1", "'-1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tx", "'\tx")]
    [InlineData("\rx", "\"'\rx\"")]
    [InlineData("\nx", "\"'\nx\"")]
    [InlineData("=HYPERLINK(\"x\",\"y\")", "\"'=HYPERLINK(\"\"x\"\",\"\"y\"\")\"")]
    [InlineData("\uFF1D1+2", "'\uFF1D1+2")]
    [InlineData("\uFF0B81", "'\uFF0B81")]
    [InlineData("\uFF0D1", "'\uFF0D1")]
    [InlineData("\uFF20SUM(A1)", "'\uFF20SUM(A1)")]
    [InlineData("\u30FC1", "\u30FC1")]
    [InlineData("a=b", "a=b")]
    [InlineData("'a", "'a")]
    [InlineData("", "")]
    public void Text_QuotesAndGuardsAgainstFormulas(string value, string cell) =>
        SnapshotCsv.Text(value).ShouldBe(cell);

    [Fact]
    public void Text_Null_IsEmpty() => SnapshotCsv.Text(null).ShouldBe(string.Empty);

    [Fact]
    public async Task SaveAsync_CreatedAtNotUtc_ThrowsBeforeWritingAnything()
    {
        // 日本時間で書き出した日時でも、名前は UTC で付けるので、UTC でないものは受け付けない
        var createdAt = NewCreatedAt();
        var snapshot = FullSnapshot(createdAt.ToOffset(TimeSpan.FromHours(9)));

        (await Should.ThrowAsync<ArgumentException>(() => SaveAsync(snapshot))).ParamName.ShouldBe("snapshot");

        (await BlobNamesAsync(NameOf(createdAt))).ShouldBeEmpty();
        (await RowsAsync(NameOf(createdAt))).ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveAsync_Null_Throws()
    {
        await using var scope = database.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<ISnapshotStore>();

        (await Should.ThrowAsync<ArgumentNullException>(() => store.SaveAsync(null!, Ct))).ParamName.ShouldBe("snapshot");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public async Task SaveAsync_UndefinedValue_ThrowsBeforeWritingAnything(int kind)
    {
        // プログラムの誤り。後ろの表の値でも、最初の表を書く前に止める
        var full = FullSnapshot(NewCreatedAt());
        var snapshot = kind switch
        {
            0 => full with { Matches = [full.Matches[0] with { VerdySide = (Side)9 }] },
            1 => full with { MyPredictions = [full.MyPredictions[0] with { Version = (MyPredictionVersion)9 }] },
            2 => full with { MyPredictions = [full.MyPredictions[0] with { Choice = (TeamOutcome)9 }] },
            3 => full with { MyPredictions = [full.MyPredictions[0] with { EvaluationSource = (EvaluationPercentagesSource)9 }] },
            4 => full with { Evaluations = [full.Evaluations[0] with { Subject = (EvaluationSubject)9 }] },
            5 => full with { PlayerReviews = [full.PlayerReviews[0] with { Position = (Position)9 }] },
            6 => full with { ReviewTags = [full.ReviewTags[0] with { Kind = (TagKind)9 }] },
            _ => full with { ReviewTags = [full.ReviewTags[0] with { Source = (TagSource)9 }] },
        };

        await Should.ThrowAsync<InvalidOperationException>(() => SaveAsync(snapshot));

        (await BlobNamesAsync(NameOf(snapshot.CreatedAt))).ShouldBeEmpty();
        (await RowsAsync(NameOf(snapshot.CreatedAt))).ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveAsync_FileAlreadyThereWithTheSameBytes_RecordsWithoutRewritingIt()
    {
        // Blob への書き込みのやり直しで、前の書き込みが届いていたとき（応答だけが失われた）
        var snapshot = FullSnapshot(NewCreatedAt());
        var name = NameOf(snapshot.CreatedAt);
        var blob = storage.SnapshotContainer.GetBlobClient(name + "/matches.csv");
        var written = await blob.UploadAsync(BinaryData.FromBytes(SnapshotCsv.Write(snapshot)[0].Content), Ct);

        var record = await SaveAsync(snapshot);

        (await blob.GetPropertiesAsync(cancellationToken: Ct)).Value.ETag.ShouldBe(written.Value.ETag);
        (await RowsAsync(name)).Select(r => r.Location).ShouldBe(record.Files.Select(f => f.Location));
        (await BlobNamesAsync(name)).Count.ShouldBe(_tables.Length);
    }

    [Fact]
    public async Task SaveAsync_FileAlreadyThereWithOtherBytes_ThrowsAndRecordsNothing()
    {
        // 上書きしない。途中で止まったときは、記録しない（それより前に書いたファイルは、記録のないまま残る）
        var snapshot = FullSnapshot(NewCreatedAt());
        var name = NameOf(snapshot.CreatedAt);
        var blob = storage.SnapshotContainer.GetBlobClient(name + "/my_predictions.csv");
        var written = await blob.UploadAsync(BinaryData.FromBytes("x"u8.ToArray()), Ct);

        await Should.ThrowAsync<InvalidOperationException>(() => SaveAsync(snapshot));

        (await blob.GetPropertiesAsync(cancellationToken: Ct)).Value.ETag.ShouldBe(written.Value.ETag);
        (await DownloadAsync($"snapshots/{name}/my_predictions.csv")).ShouldBe("x"u8.ToArray());
        (await BlobNamesAsync(name)).ShouldBe(
            [$"{name}/matches.csv", $"{name}/model_forecasts.csv", $"{name}/model_score_probabilities.csv", $"{name}/my_predictions.csv"],
            ignoreOrder: true);
        (await RowsAsync(name)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveAsync_SameSnapshotTwice_SecondFailsOnTheLocationIndexAndKeepsOneSetOfRecords()
    {
        // 2回目は、ファイルは同じ中身なので書かずに進み、記録が場所の一意の索引でぶつかる（同じミリ秒に2回書き出したとき。プログラムの誤りとして 500）
        var snapshot = FullSnapshot(NewCreatedAt());
        await SaveAsync(snapshot);

        var exception = await Should.ThrowAsync<DbUpdateException>(() => SaveAsync(snapshot));

        var sql = exception.InnerException.ShouldBeOfType<SqlException>();
        (sql.Number, sql.Errors[0].Message.Contains("'IX_SnapshotRecords_Location'", StringComparison.Ordinal)).ShouldBe((2601, true));
        (await RowsAsync(NameOf(snapshot.CreatedAt))).Count.ShouldBe(_tables.Length);
    }

    [Fact]
    public async Task SaveAsync_CancelledRightAfterTheLastFileIsWritten_StillRecords()
    {
        // 全部のファイルを書いた直後に取り消された。そろった書き出しを、記録のないままにしない
        var snapshot = FullSnapshot(NewCreatedAt());
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var scope = database.CreateScope();
        var store = new BlobSnapshotStore(
            new CancelAfterUploadsContainer(storage.SnapshotContainer, cancellation, _tables.Length),
            scope.ServiceProvider.GetRequiredService<IDbContextFactory<VerdyForecastDbContext>>());

        var record = await store.SaveAsync(snapshot, cancellation.Token);

        cancellation.IsCancellationRequested.ShouldBeTrue();
        (await RowsAsync(record.Name)).Select(r => r.Location).ShouldBe(record.Files.Select(f => f.Location));
    }

    [Fact]
    public async Task SaveAsync_CancelledAfterTheFirstFile_ThrowsAndRecordsNothing()
    {
        var snapshot = FullSnapshot(NewCreatedAt());
        var name = NameOf(snapshot.CreatedAt);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var scope = database.CreateScope();
        var store = new BlobSnapshotStore(
            new CancelAfterUploadsContainer(storage.SnapshotContainer, cancellation, 1),
            scope.ServiceProvider.GetRequiredService<IDbContextFactory<VerdyForecastDbContext>>());

        await Should.ThrowAsync<OperationCanceledException>(() => store.SaveAsync(snapshot, cancellation.Token));

        (await BlobNamesAsync(name)).ShouldBe([$"{name}/matches.csv"]);
        (await RowsAsync(name)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveAsync_DoesNotSavePendingRepositoryChanges()
    {
        // 書き出しの記録は、別の DbContext ですぐに保存する。同じスコープのリポジトリの保存待ちの変更は、一緒に保存されない
        var source = TestData.NewSource();
        var teamId = new ExternalId(source, "team-1");
        SnapshotRecord record;
        await using (var scope = database.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ITeamRepository>().AddAsync(Team.Create(TestData.NameOf("チーム1")), teamId, Ct);
            record = await scope.ServiceProvider.GetRequiredService<ISnapshotStore>().SaveAsync(new Snapshot(NewCreatedAt(), [], [], [], [], [], [], []), Ct);
        }

        await using var other = database.CreateScope();
        (await other.ServiceProvider.GetRequiredService<ITeamRepository>().FindByExternalIdAsync(teamId, Ct)).ShouldBeNull();
        (await RowsAsync(record.Name)).Count.ShouldBe(_tables.Length);
    }

    private static DateTimeOffset NewCreatedAt() => _firstCreatedAt.AddSeconds(Interlocked.Increment(ref _sequence));

    private static string NameOf(DateTimeOffset createdAt) =>
        createdAt.UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);

    private static string R(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static long ParseBits(string cell) => BitConverter.DoubleToInt64Bits(double.Parse(cell, NumberStyles.Float, CultureInfo.InvariantCulture));

    // すべての表に行があり、列挙のすべての値と、慣らしのシーズンの予想とそうでない予想と、値がない欄、" と , を含む名前、数式に見える名前、端数のある日時、UTC でない日時を含むスナップショット
    private static Snapshot FullSnapshot(DateTimeOffset createdAt)
    {
        var verdy = TestData.NameOf("東京ヴェルディ");
        var opponent = TestData.NameOf("相手, FC");
        var a = TestData.NameOf("A");
        var v1 = TestData.NameOf("v1");
        var forecast = ModelData.NewForecast(new MatchId(1), v1, _forecastCreatedAt);
        var enteredAt = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var revealedAt = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero).AddTicks(9);
        var match2EnteredAt = new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);
        return new Snapshot(
            createdAt,
            [
                new SnapshotMatch(
                    new MatchId(1), SeasonOf("2026-27"), new DateTimeOffset(2026, 12, 5, 5, 0, 0, TimeSpan.Zero).AddTicks(1234567),
                    new TeamId(10), verdy, new TeamId(20), opponent, Score.Create(2, 1).Value, false, Side.Home),
                new SnapshotMatch(
                    new MatchId(2), SeasonOf("2026-27"), new DateTimeOffset(2026, 12, 12, 14, 0, 0, TimeSpan.FromHours(9)),
                    new TeamId(30), a, new TeamId(10), verdy, Score.Create(0, 0).Value, true, Side.Away),
                new SnapshotMatch(
                    new MatchId(3), SeasonOf("2025"), new DateTimeOffset(2025, 5, 10, 5, 0, 0, TimeSpan.Zero),
                    new TeamId(20), opponent, new TeamId(30), a, Score.Create(1, 3).Value, false, null),
            ],
            [
                new SnapshotForecast(forecast, IsBurnIn: false),
                new SnapshotForecast(
                    ModelData.NewForecast(new MatchId(2), v1, new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero), 1500, 1500.5, 1.25, 1.5), IsBurnIn: true),
            ],
            [
                new SnapshotMyPrediction(
                    new MatchId(1), MyPredictionVersion.BeforeModelReveal, TeamOutcome.Win, TeamScore.Create(2, 1).Value, null, Percentages(60, 25, 15),
                    EvaluationPercentagesSource.ConvertedByRuleV1, new DateTimeOffset(2026, 12, 2, 11, 30, 0, 500, TimeSpan.Zero), enteredAt, revealedAt),
                new SnapshotMyPrediction(
                    new MatchId(1), MyPredictionVersion.Final, TeamOutcome.Draw, TeamScore.Create(1, 1).Value, Percentages(35, 40, 25), Percentages(35, 40, 25),
                    EvaluationPercentagesSource.Entered, new DateTimeOffset(2026, 12, 4, 13, 0, 0, TimeSpan.Zero), enteredAt, revealedAt),
                new SnapshotMyPrediction(
                    new MatchId(2), MyPredictionVersion.Final, TeamOutcome.Loss, TeamScore.Create(0, 2).Value, null, Percentages(15, 25, 60),
                    EvaluationPercentagesSource.ConvertedByRuleV1, match2EnteredAt, match2EnteredAt, null),
            ],
            [
                Evaluation(EvaluationSubject.Model, 0.1 + 0.2, 1.0 / 7, 1e-7, true, new PredictedScoreResult(true, false), new UsedForecast(v1, forecast.CreatedAt, forecast.DataAsOf)),
                Evaluation(EvaluationSubject.MyPredictionBeforeReveal, 0.5, 0.25, 2.0, false, new PredictedScoreResult(false, true), null),
                Evaluation(EvaluationSubject.MyPredictionFinal, 0, 1, Math.Log(2), true, new PredictedScoreResult(true, true), null),
                Evaluation(EvaluationSubject.UniformBaseline, 2.0 / 9, 2.0 / 3, Math.Log(3), false, null, null),
                Evaluation(EvaluationSubject.LeagueFrequencyBaseline, 123456789.125, 0.001, 0.0001, true, null, null),
            ],
            [
                PlayerReview(1, 5, "選手 \"10番\"", Position.Forward, Appearance(5, 90, goals: 2, assists: 1), Rating(5, 6.5m, 7.0m), new MvpSelection(new PlayerId(5), IsManual: true)),
                PlayerReview(1, 6, "GK", Position.Goalkeeper, Appearance(6, 90), Rating(6, 5.5m, null), null),
                PlayerReview(1, 7, "DF", Position.Defender, Appearance(7, 70, yellowCards: 2, sentOff: true, ownGoals: 1), null, null),
                PlayerReview(2, 8, "MF", Position.Midfielder, Appearance(8, 120, assists: 3, yellowCards: 1), Rating(8, null, 10.0m), new MvpSelection(new PlayerId(8), IsManual: false)),
            ],
            [
                new SnapshotReviewTag(new MatchId(1), new TagId(3), TestData.NameOf("前からの守備"), TagKind.Good, TagSource.Suggested),
                new SnapshotReviewTag(new MatchId(1), new TagId(4), TestData.NameOf("=セットプレーの失点"), TagKind.Bad, TagSource.Manual),
            ],
            [
                new SnapshotTeamStats(new MatchId(1), IsVerdy: true, TeamMatchStats.Create(55, 12, 5, 6, 110.500m, 150).Value),
                new SnapshotTeamStats(new MatchId(1), IsVerdy: false, TeamMatchStats.Create(null, 8, null, 2, null, null).Value),
            ]);

        static Season SeasonOf(string value) => Season.Create(value).Value;

        static OutcomePercentages Percentages(int win, int draw, int loss) => OutcomePercentages.Create(win, draw, loss).Value;

        static MatchEvaluation Evaluation(
            EvaluationSubject subject, double rps, double brier, double logLoss, bool hit, PredictedScoreResult? score, UsedForecast? used) =>
            new(new MatchId(1), subject, new PredictionEvaluation(new ForecastScores(rps, brier, logLoss, hit), score), used);

        static PlayerAppearance Appearance(
            int playerId, int minutes, int goals = 0, int assists = 0, int yellowCards = 0, bool sentOff = false, int ownGoals = 0) =>
            PlayerAppearance.Create(new PlayerId(playerId), minutes, goals, assists, yellowCards, sentOff, ownGoals).Value;

        static PlayerRating Rating(int playerId, decimal? reference, decimal? final) =>
            new(
                new PlayerId(playerId),
                reference is { } r ? RatingScore.Create(r).Value : null,
                final is { } f ? RatingScore.Create(f).Value : null);

        static SnapshotPlayerReview PlayerReview(
            int matchId, int playerId, string name, Position position, PlayerAppearance appearance, PlayerRating? rating, MvpSelection? mvp) =>
            new(new MatchId(matchId), new PlayerId(playerId), TestData.NameOf(name), position, appearance, rating, mvp);
    }

    private async Task<SnapshotRecord> SaveAsync(Snapshot snapshot)
    {
        await using var scope = database.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISnapshotStore>().SaveAsync(snapshot, Ct);
    }

    // 表のファイルの行（最後の行も CRLF で終わるので、最後の空の要素は除く）
    private async Task<string[]> LinesAsync(SnapshotRecord record, string table)
    {
        var text = Encoding.UTF8.GetString(await DownloadAsync(record.Files.Single(f => f.Location.EndsWith("/" + table + ".csv", StringComparison.Ordinal)).Location));
        var lines = text.Split("\r\n");
        lines[^1].ShouldBeEmpty();
        return lines[..^1];
    }

    private async Task<List<SnapshotRecordRow>> RowsAsync(string name)
    {
        await using var scope = database.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().SnapshotRecords.AsNoTracking()
            .Where(r => r.Name == name)
            .OrderBy(r => r.Id)
            .ToListAsync(Ct);
    }

    // 場所（snapshots/...）の Blob の中身
    private async Task<byte[]> DownloadAsync(string location)
    {
        location.ShouldStartWith("snapshots/");
        var blob = await storage.SnapshotContainer.GetBlobClient(location["snapshots/".Length..]).DownloadContentAsync(Ct);
        return blob.Value.Content.ToArray();
    }

    // その書き出しの名前の Blob の名前
    private async Task<List<string>> BlobNamesAsync(string name)
    {
        var names = new List<string>();
        await foreach (var item in storage.SnapshotContainer.GetBlobsAsync(new GetBlobsOptions { Prefix = name + "/" }, Ct))
        {
            names.Add(item.Name);
        }

        return names;
    }

    // 決めた数のファイルを書いた直後に取り消すコンテナ（保存が呼ぶ、書き込みだけを本物に渡す）
    private sealed class CancelAfterUploadsContainer(BlobContainerClient inner, CancellationTokenSource cancellation, int uploads) : BlobContainerClient()
    {
        private int _uploaded;

        public override BlobClient GetBlobClient(string blobName) => new CancelAfterUploadBlob(inner.GetBlobClient(blobName), this);

        public async Task UploadedAsync()
        {
            if (++_uploaded == uploads)
            {
                await cancellation.CancelAsync();
            }
        }
    }

    private sealed class CancelAfterUploadBlob(BlobClient inner, CancelAfterUploadsContainer container) : BlobClient()
    {
        public override async Task<Response<BlobContentInfo>> UploadAsync(
            BinaryData content,
            BlobUploadOptions options,
            CancellationToken cancellationToken = default)
        {
            var response = await inner.UploadAsync(content, options, cancellationToken);
            await container.UploadedAsync();
            return response;
        }
    }
}
