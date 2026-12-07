using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

/// <summary>
/// モデルの表（ModelVersions、Forecasts、TeamRatings、Evaluations）の結合テストの作り物のデータと、読み戻しの比べ方（4-1c）。
/// モデルのバージョンは、アプリが書かない表なので、4-7 で手で入れるのと同じく、列を並べた INSERT で入れる（値はパラメーター）。
/// バージョンの行は変えられず、消せない（トリガー）ので、同じクラスのテストが入れたバージョンも残る。名前はテストごとに新しいものを使い、
/// バージョンや試合のすべてを読むユースケース（レーティングの計算し直し、予想の作り直し、答え合わせ）のテストは、1つのテストだけのクラスにする。
/// double は、丸めずに保存して同じビットで読み戻すことを確かめる（値が同じでも、-0.0 と 0.0 のように、ビットの違いを見るため）。
/// </summary>
internal static class ModelData
{
    /// <summary>係数（10進では丸めないと書けない値。丸めて保存すると、読み戻した値がビットで違う）。</summary>
    public static readonly double HomeIntercept = 0.1 + 0.2;

    public static readonly double AwayIntercept = Math.BitIncrement(0.07);

    public static readonly double Slope = 1.0 / 7.0;

    /// <summary>係数の推定の締め切り（UTC。100ns の端数つき。<see cref="TestData.Kickoff"/> より前）。</summary>
    public static readonly DateTimeOffset Cutoff = new DateTimeOffset(2026, 6, 30, 15, 0, 0, TimeSpan.Zero).AddTicks(1);

    /// <summary>Elo の計算を始めたシーズン（予想の作り物に使う）。</summary>
    public static readonly Season EloStartSeason = Season.Create("2025").Value;

    /// <summary>テストごとのモデルのバージョンの名前（名前の CHECK に合う、英数字と - だけ）。</summary>
    public static Name NewVersionName() => TestData.NameOf("v-" + Guid.NewGuid().ToString("N")[..12]);

    /// <summary>
    /// モデルのバージョンを、列を並べた INSERT で入れる（4-7 で手で入れるのと同じ。値はパラメーター）。
    /// 締め切りは、オフセットも含めてそのまま送る（UTC 以外のオフセットは CHECK が断る）。
    /// </summary>
    public static Task InsertVersionAsync(
        TestDatabase database,
        string name,
        double eloK = 20,
        double eloHomeAdvantage = 50,
        double eloCarryOver = 0.8,
        DateTimeOffset? coefficientsDataCutoff = null,
        bool beatsBaselines = true) =>
        RawSql.InsertAsync(database, "ModelVersions", new Dictionary<string, object?>
        {
            ["Name"] = name,
            ["EloK"] = eloK,
            ["EloHomeAdvantage"] = eloHomeAdvantage,
            ["EloCarryOver"] = eloCarryOver,
            ["HomeIntercept"] = HomeIntercept,
            ["AwayIntercept"] = AwayIntercept,
            ["Slope"] = Slope,
            ["CoefficientsDataCutoff"] = coefficientsDataCutoff ?? Cutoff,
            ["BeatsBaselines"] = beatsBaselines,
        });

    /// <summary>新しい名前のモデルのバージョンを入れて、名前を返す。</summary>
    public static async Task<Name> InsertNewVersionAsync(TestDatabase database, bool beatsBaselines = true)
    {
        var name = NewVersionName();
        await InsertVersionAsync(database, name.Value, beatsBaselines: beatsBaselines);
        return name;
    }

    /// <summary>新しいスコープで、2つのチームと、そのチームどうしの予定の試合（キックオフは指定の順。足した順に ID が大きくなる）を足して保存する。</summary>
    public static async Task<(TeamId Home, TeamId Away, MatchId[] Matches)> SaveMatchesAsync(TestDatabase database, params DateTimeOffset[] kickoffs)
    {
        var source = TestData.NewSource();
        var home = await TestData.SaveTeamAsync(database, "ホーム", new ExternalId(source, "home"));
        var away = await TestData.SaveTeamAsync(database, "アウェイ", new ExternalId(source, "away"));
        await using var scope = database.CreateScope();
        var matches = new List<MatchId>();
        foreach (var (kickoff, i) in kickoffs.Select((kickoff, i) => (kickoff, i)))
        {
            var match = TestData.ScheduledMatch(home, away, kickoff);
            await scope.ServiceProvider.GetRequiredService<IMatchRepository>()
                .AddAsync(match, new ExternalId(source, "match-" + i), TestContext.Current.CancellationToken);
            matches.Add(match.Id);
        }

        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(TestContext.Current.CancellationToken);
        return (home, away, [.. matches]);
    }

    /// <summary>
    /// 新しいスコープで、2つのシーズンの試合を足して保存する。2025: ヴェルディ 2-1 A、B 1-1 ヴェルディ、A 0-3 B（どれも終わった試合）。
    /// 2026-27: ヴェルディ対 B（予定。キックオフは <see cref="TestData.Kickoff"/>）。2025 が Elo の慣らしのシーズンになり、
    /// 次の試合の予想は、両チームの Elo が 1500 とも、互いとも違う値になる。
    /// </summary>
    public static async Task<TwoSeasons> SaveTwoSeasonsAsync(TestDatabase database)
    {
        var source = TestData.NewSource();
        var verdyExternalId = new ExternalId(source, "verdy");
        var verdy = await TestData.SaveTeamAsync(database, "ヴェルディ", verdyExternalId);
        var a = await TestData.SaveTeamAsync(database, "A", new ExternalId(source, "a"));
        var b = await TestData.SaveTeamAsync(database, "B", new ExternalId(source, "b"));
        Match[] finished =
        [
            Finished(new DateTimeOffset(2025, 3, 1, 5, 0, 0, TimeSpan.Zero), verdy, a, 2, 1),
            Finished(new DateTimeOffset(2025, 4, 5, 5, 0, 0, TimeSpan.Zero), b, verdy, 1, 1),
            Finished(new DateTimeOffset(2025, 5, 10, 5, 0, 0, TimeSpan.Zero), a, b, 0, 3),
        ];
        var next = TestData.ScheduledMatch(verdy, b);
        await using var scope = database.CreateScope();
        var matches = scope.ServiceProvider.GetRequiredService<IMatchRepository>();
        foreach (var (match, i) in finished.Append(next).Select((match, i) => (match, i)))
        {
            await matches.AddAsync(match, new ExternalId(source, "match-" + i), TestContext.Current.CancellationToken);
        }

        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(TestContext.Current.CancellationToken);
        return new TwoSeasons(new VerdyTeamSettings(verdyExternalId), verdy, [.. finished.Select(m => m.Id)], next.Id);

        static Match Finished(DateTimeOffset kickoff, TeamId home, TeamId away, int homeGoals, int awayGoals)
        {
            var match = Match.Schedule(EloStartSeason, KickoffTime.From(kickoff), home, away).Value;
            match.RecordResult(Score.Create(homeGoals, awayGoals).Value).IsSuccess.ShouldBeTrue();
            return match;
        }
    }

    /// <summary>
    /// 予想の作り物（Domain の読み戻しの作り方で作る）。対になる値（作った日時と材料の時点、両チームの Elo、期待得点）は、どれも違う値にする
    /// （列を取り違えて保存・読み戻しをしても、気づけるように）。分布は期待得点から作る。
    /// </summary>
    public static Forecast NewForecast(
        MatchId matchId,
        Name version,
        DateTimeOffset createdAt,
        double homeRating = 1523.4567890123457,
        double awayRating = 1488.2500000000002,
        double homeGoals = 1.7,
        double awayGoals = 0.8) =>
        NewForecast(matchId, version, createdAt, homeRating, awayRating, ExpectedGoals.Create(homeGoals, awayGoals).Value, null);

    /// <summary>分布を指定した予想の作り物（期待得点と分布は合っていなくてよい。読み戻しの作り方は、合っているかを確かめないため）。</summary>
    public static Forecast NewForecast(MatchId matchId, Name version, DateTimeOffset createdAt, ScoreDistribution distribution) =>
        NewForecast(matchId, version, createdAt, 1523.4567890123457, 1488.2500000000002, ExpectedGoals.Create(1.7, 0.8).Value, distribution);

    /// <summary>double が、同じビットであること（-0.0 と 0.0 も区別する）。</summary>
    public static void ShouldBeBitIdentical(this double actual, double expected, string name) =>
        BitConverter.DoubleToInt64Bits(actual).ShouldBe(BitConverter.DoubleToInt64Bits(expected), $"{name}: {actual:R} と {expected:R}");

    /// <summary>日時が、オフセットも含めて同じであること（DateTimeOffset の == は、同じ時点ならオフセットが違っても等しいとするため）。</summary>
    public static void ShouldBeExactly(this DateTimeOffset actual, DateTimeOffset expected, string name) =>
        actual.EqualsExact(expected).ShouldBeTrue($"{name}: {actual:O} と {expected:O}");

    /// <summary>読み戻した予想が、すべての値で同じであること（double はビット、日時はオフセットまで。分布は 121 のマスすべて）。</summary>
    public static void ShouldMatch(this Forecast actual, Forecast expected)
    {
        (actual.MatchId, actual.ModelVersionName, actual.EloStartSeason).ShouldBe((expected.MatchId, expected.ModelVersionName, expected.EloStartSeason));
        actual.CreatedAt.ShouldBeExactly(expected.CreatedAt, nameof(Forecast.CreatedAt));
        actual.DataAsOf.ShouldBeExactly(expected.DataAsOf, nameof(Forecast.DataAsOf));
        actual.HomeRatingBefore.ShouldBeBitIdentical(expected.HomeRatingBefore, nameof(Forecast.HomeRatingBefore));
        actual.AwayRatingBefore.ShouldBeBitIdentical(expected.AwayRatingBefore, nameof(Forecast.AwayRatingBefore));
        actual.ExpectedGoals.Home.ShouldBeBitIdentical(expected.ExpectedGoals.Home, "ExpectedGoals.Home");
        actual.ExpectedGoals.Away.ShouldBeBitIdentical(expected.ExpectedGoals.Away, "ExpectedGoals.Away");
        actual.Distribution.All.Select(cell => cell.Score).ShouldBe(expected.Distribution.All.Select(cell => cell.Score));
        actual.Distribution.All.Select(cell => BitConverter.DoubleToInt64Bits(cell.Probability))
            .ShouldBe(expected.Distribution.All.Select(cell => BitConverter.DoubleToInt64Bits(cell.Probability)));
    }

    /// <summary>読み戻したレーティングの変化が、並びも含めて、すべての値で同じであること（double はビット）。</summary>
    public static void ShouldMatch(this IReadOnlyList<RatingChange> actual, IReadOnlyList<RatingChange> expected)
    {
        actual.Select(change => (change.MatchId, change.Kickoff, change.Home.TeamId, change.Away.TeamId))
            .ShouldBe(expected.Select(change => (change.MatchId, change.Kickoff, change.Home.TeamId, change.Away.TeamId)));
        actual.SelectMany(Bits).ShouldBe(expected.SelectMany(Bits));
        foreach (var (read, saved) in actual.Zip(expected))
        {
            read.Kickoff.Utc.ShouldBeExactly(saved.Kickoff.Utc, nameof(RatingChange.Kickoff));
        }

        static IEnumerable<long> Bits(RatingChange change) =>
            new[] { change.Home.Before, change.Home.After, change.Away.Before, change.Away.After }.Select(BitConverter.DoubleToInt64Bits);
    }

    /// <summary>読み戻した答え合わせの結果が、すべての値で同じであること（double はビット、日時はオフセットまで）。</summary>
    public static void ShouldMatch(this MatchEvaluation actual, MatchEvaluation expected)
    {
        actual.ShouldBe(expected);
        actual.Evaluation.Outcome.Rps.ShouldBeBitIdentical(expected.Evaluation.Outcome.Rps, nameof(ForecastScores.Rps));
        actual.Evaluation.Outcome.Brier.ShouldBeBitIdentical(expected.Evaluation.Outcome.Brier, nameof(ForecastScores.Brier));
        actual.Evaluation.Outcome.LogLoss.ShouldBeBitIdentical(expected.Evaluation.Outcome.LogLoss, nameof(ForecastScores.LogLoss));
        if (expected.Forecast is { } used)
        {
            var read = actual.Forecast.ShouldNotBeNull();
            read.CreatedAt.ShouldBeExactly(used.CreatedAt, nameof(UsedForecast.CreatedAt));
            read.DataAsOf.ShouldBeExactly(used.DataAsOf, nameof(UsedForecast.DataAsOf));
        }
    }

    private static Forecast NewForecast(
        MatchId matchId,
        Name version,
        DateTimeOffset createdAt,
        double homeRating,
        double awayRating,
        ExpectedGoals expectedGoals,
        ScoreDistribution? distribution) =>
        Forecast.Restore(
            matchId,
            version,
            createdAt,
            createdAt.AddHours(-1).AddTicks(-3),
            homeRating,
            awayRating,
            expectedGoals,
            distribution ?? ScoreDistribution.FromExpectedGoals(expectedGoals),
            EloStartSeason).Value;
}

/// <summary><see cref="ModelData.SaveTwoSeasonsAsync"/> で足した試合。</summary>
/// <param name="Settings">ヴェルディを見つける設定。</param>
/// <param name="Verdy">ヴェルディのチーム。</param>
/// <param name="Finished">2025 の終わった試合（ヴェルディの試合は最初の2つ。ID の順）。</param>
/// <param name="Next">2026-27 のヴェルディの次の試合。</param>
internal sealed record TwoSeasons(VerdyTeamSettings Settings, TeamId Verdy, MatchId[] Finished, MatchId Next);

/// <summary>保存の回数を数える <see cref="IUnitOfWork"/>。本物の保存の前に、ほかの処理を差し込める（同時の保存を再現するため）。</summary>
internal sealed class CountingUnitOfWork(IUnitOfWork inner) : IUnitOfWork
{
    public int SaveCount { get; private set; }

    /// <summary>本物の保存の前に1回だけ動かす処理（null なら何もしない）。</summary>
    public Func<Task>? BeforeFirstSave { get; set; }

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        SaveCount++;
        if (BeforeFirstSave is { } before)
        {
            BeforeFirstSave = null;
            await before();
        }

        await inner.SaveChangesAsync(cancellationToken);
    }
}
