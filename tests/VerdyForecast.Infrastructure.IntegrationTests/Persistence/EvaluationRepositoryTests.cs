using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// 答え合わせの結果のリポジトリが、3-1 のポートの約束を、本物の SQL Server で守るか（作業指示書の「4-1c で決めたこと」）。
/// 評価指標を丸めずに保存して同じビットで読み戻すこと、使った予想の日時をオフセットまで読み戻すこと（答え合わせし直した結果と比べて
/// 「変わらない」にするため）、対象を名前で保存すること、置き換え（消す・変える・足す。同じスコープで2回。空）、ほかの試合の行を変えないこと、
/// ほかの試合の行を渡したら何も変えずに例外にすることを確かめる。
/// </summary>
public class EvaluationRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Replaced_IsReadBackWithTheSameValues_ForEverySubject()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        var rows = AllSubjects(matches[0], version);
        await ReplaceAndSaveAsync(matches[0], rows);

        await using var scope = database.CreateScope();
        var read = (await Evaluations(scope).ListAsync(Ct)).Where(e => e.MatchId == matches[0]).OrderBy(e => e.Subject).ToList();

        read.Count.ShouldBe(rows.Count);
        foreach (var (actual, expected) in read.Zip(rows))
        {
            actual.ShouldMatch(expected);
        }
    }

    [Fact]
    public async Task Replaced_StoresTheSubjectsByName()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        await ReplaceAndSaveAsync(matches[0], AllSubjects(matches[0], version));

        var subjects = await RawSql.ScalarAsync(
            database,
            "SELECT STRING_AGG(Subject, N',') WITHIN GROUP (ORDER BY Subject) FROM Evaluations WHERE MatchId = @matchId",
            new SqlParameter("@matchId", matches[0].Value));

        subjects.ShouldBe("LeagueFrequencyBaseline,Model,MyPredictionBeforeReveal,MyPredictionFinal,UniformBaseline");
    }

    [Fact]
    public async Task ReplaceForMatchAsync_AfterListingAll_LeavesOtherMatchesAlone()
    {
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff, TestData.Kickoff.AddDays(7));
        await ReplaceAndSaveAsync(matches[0], [Baseline(matches[0], EvaluationSubject.UniformBaseline, 0.25)]);
        var kept = Baseline(matches[1], EvaluationSubject.UniformBaseline, 0.5);
        await ReplaceAndSaveAsync(matches[1], [kept]);
        var replacement = Baseline(matches[0], EvaluationSubject.LeagueFrequencyBaseline, 0.125);

        // すべての結果を読んで、ほかの試合の行も変更の追跡に入れておく
        await using (var scope = database.CreateScope())
        {
            (await Evaluations(scope).ListAsync(Ct)).Count.ShouldBeGreaterThanOrEqualTo(2);
            await Evaluations(scope).ReplaceForMatchAsync(matches[0], [replacement], Ct);

            var listed = await Evaluations(scope).ListAsync(Ct);
            listed.Where(e => e.MatchId == matches[0]).ShouldHaveSingleItem().ShouldMatch(replacement);
            listed.Where(e => e.MatchId == matches[1]).ShouldHaveSingleItem().ShouldMatch(kept);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        var read = await Evaluations(other).ListAsync(Ct);
        read.Where(e => e.MatchId == matches[0]).ShouldHaveSingleItem().ShouldMatch(replacement);
        read.Where(e => e.MatchId == matches[1]).ShouldHaveSingleItem().ShouldMatch(kept);
    }

    [Fact]
    public async Task ReplaceForMatchAsync_InAFreshScope_DeletesChangesAndAddsRows()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        var all = AllSubjects(matches[0], version);
        await ReplaceAndSaveAsync(matches[0], [all[0], Baseline(matches[0], EvaluationSubject.UniformBaseline, 0.25)]);
        MatchEvaluation[] replacement = [Baseline(matches[0], EvaluationSubject.UniformBaseline, 0.375), all[4]];

        await ReplaceAndSaveAsync(matches[0], replacement);

        await using var scope = database.CreateScope();
        var read = (await Evaluations(scope).ListAsync(Ct)).Where(e => e.MatchId == matches[0]).OrderBy(e => e.Subject).ToList();
        read.Count.ShouldBe(2);
        read[0].ShouldMatch(replacement[0]);
        read[1].ShouldMatch(replacement[1]);
    }

    [Fact]
    public async Task ReplaceForMatchAsync_TwiceInOneScopeThenEmpty_KeepsTheLastReplacement()
    {
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff, TestData.Kickoff.AddDays(7));
        await ReplaceAndSaveAsync(matches[0], [Baseline(matches[0], EvaluationSubject.UniformBaseline, 0.25)]);
        var second = Baseline(matches[0], EvaluationSubject.LeagueFrequencyBaseline, 0.75);
        await using (var scope = database.CreateScope())
        {
            // 1回目は、DB にある対象を変え、DB にない対象を足す（DB から読んだ行ではなく、変更の追跡の中から消さないと、1回目に足した
            // 行が残り、2回目に同じキーを足せない。作業指示書の「4-1c で決めたこと」の読み方）
            await Evaluations(scope).ReplaceForMatchAsync(
                matches[0],
                [Baseline(matches[0], EvaluationSubject.UniformBaseline, 0.5), Baseline(matches[0], EvaluationSubject.LeagueFrequencyBaseline, 0.5)],
                Ct);
            await Evaluations(scope).ReplaceForMatchAsync(matches[0], [second], Ct);

            (await Evaluations(scope).ListAsync(Ct)).Where(e => e.MatchId == matches[0]).ShouldHaveSingleItem().ShouldMatch(second);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using (var scope = database.CreateScope())
        {
            (await Evaluations(scope).ListAsync(Ct)).Where(e => e.MatchId == matches[0]).ShouldHaveSingleItem().ShouldMatch(second);
        }

        await ReplaceAndSaveAsync(matches[0], []);

        await using var other = database.CreateScope();
        (await Evaluations(other).ListAsync(Ct)).Where(e => e.MatchId == matches[0]).ShouldBeEmpty();
    }

    [Fact]
    public async Task ReplaceForMatchAsync_WithARowOfAnotherMatchOrNull_ThrowsBeforeChangingAnything()
    {
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff, TestData.Kickoff.AddDays(7));
        var stored = Baseline(matches[0], EvaluationSubject.UniformBaseline, 0.25);
        await ReplaceAndSaveAsync(matches[0], [stored]);
        await using var scope = database.CreateScope();
        var repository = Evaluations(scope);

        // 正しい行のあとに、ほかの試合の行や null がある（先頭の行だけを確かめる実装では、見逃す）
        var otherMatch = await Should.ThrowAsync<ArgumentException>(() => repository.ReplaceForMatchAsync(
            matches[0], [Baseline(matches[0], EvaluationSubject.UniformBaseline, 0.5), Baseline(matches[1], EvaluationSubject.UniformBaseline, 0.5)], Ct));
        var nullRow = await Should.ThrowAsync<ArgumentException>(() => repository.ReplaceForMatchAsync(
            matches[0], [Baseline(matches[0], EvaluationSubject.UniformBaseline, 0.5), null!], Ct));

        (otherMatch.ParamName, nullRow.ParamName).ShouldBe(("evaluations", "evaluations"));
        (await repository.ListAsync(Ct)).Where(e => e.MatchId == matches[0]).ShouldHaveSingleItem().ShouldMatch(stored);
        (await repository.ListAsync(Ct)).Where(e => e.MatchId == matches[1]).ShouldBeEmpty();
    }

    // 5つの対象すべての行（対象の順）。対になる値（予想スコアの一致と得失点差の一致、使った予想の作った日時と材料の時点）は違う値にし、
    // 評価指標は 10進では丸めないと書けない値にする。対数損失が -0.0 の行（確率 1 の予想が当たったとき）も入れる
    private static List<MatchEvaluation> AllSubjects(MatchId matchId, Name version) =>
    [
        new(
            matchId,
            EvaluationSubject.Model,
            new PredictionEvaluation(new ForecastScores(0.1 + 0.2, 1.0 / 3.0, Math.BitIncrement(0.7), Hit: true), new PredictedScoreResult(ExactScore: false, GoalDifference: true)),
            new UsedForecast(version, TestData.BeforeKickoff, TestData.BeforeKickoff.AddHours(-1).AddTicks(-3))),
        new(
            matchId,
            EvaluationSubject.MyPredictionBeforeReveal,
            new PredictionEvaluation(new ForecastScores(0, 0, -0.0, Hit: true), new PredictedScoreResult(ExactScore: true, GoalDifference: true)),
            Forecast: null),
        new(
            matchId,
            EvaluationSubject.MyPredictionFinal,
            new PredictionEvaluation(new ForecastScores(0.5, 0.75, 2.3025850929940455, Hit: false), new PredictedScoreResult(ExactScore: false, GoalDifference: false)),
            Forecast: null),
        Baseline(matchId, EvaluationSubject.UniformBaseline, 2.0 / 9.0),
        Baseline(matchId, EvaluationSubject.LeagueFrequencyBaseline, Math.BitDecrement(0.2)),
    ];

    // ベースラインの行（予想スコアも、使った予想もない）
    private static MatchEvaluation Baseline(MatchId matchId, EvaluationSubject subject, double rps) =>
        new(matchId, subject, new PredictionEvaluation(new ForecastScores(rps, rps * 2, rps * 3, Hit: false), Score: null), Forecast: null);

    private static IEvaluationRepository Evaluations(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IEvaluationRepository>();

    private static IUnitOfWork UnitOfWork(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

    private async Task ReplaceAndSaveAsync(MatchId matchId, IReadOnlyList<MatchEvaluation> evaluations)
    {
        await using var scope = database.CreateScope();
        await Evaluations(scope).ReplaceForMatchAsync(matchId, evaluations, Ct);
        await UnitOfWork(scope).SaveChangesAsync(Ct);
    }
}
