using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Evaluation;

/// <summary>
/// 成績のまとめ（画面 S4。3-2b-3）。日程は ForecastScenario で、チーム1をヴェルディとする。
/// 終わったヴェルディの試合は、2024年の ID 1、4、5 と、2025年の ID 7、10。答え合わせの結果は、テストの中で作り物を入れる。
/// </summary>
public class EvaluationReportTests
{
    private static readonly TeamId _verdy = ForecastScenario.Team1;
    private static readonly EvaluationSubject[] _allSubjects = Enum.GetValues<EvaluationSubject>();

    [Fact]
    public void Build_SeasonsInOrderWithFinishedAndPairedCounts()
    {
        // 2025年の ID 7 と 10 は5つの対象がそろっている。2024年の ID 5 はモデルがないので比べない
        var scenario = ForecastScenario.Create();
        List<MatchEvaluation> rows = [.. AllSubjects(7, 0.1), .. AllSubjects(10, 0.3), .. AllSubjects(5, 0.2).Where(r => r.Subject != EvaluationSubject.Model)];

        var report = EvaluationReport.Build(scenario.History, _verdy, rows);

        report.Seasons.Select(s => (s.Season, s.FinishedMatchCount, s.PairedMatchCount)).ShouldBe(
        [
            (Make.SeasonOf("2024"), 3, 0),
            (Make.SeasonOf("2025"), 2, 2),
        ]);
        report.Seasons[0].Paired.ShouldBeNull();
        report.Overall.ShouldNotBeNull().MatchCount.ShouldBe(2);
    }

    [Fact]
    public void Build_SuspendedMatch_CountsAsFinishedButNotPaired()
    {
        // 始まってから中断して、決め直してから終わった試合（ID 13）は、答え合わせの行がないので比べないが、終わった試合には数える（3-2c）
        var scenario = ForecastScenario.Create();
        scenario.Target.Suspend().ShouldSucceed();
        scenario.Target.Reschedule(KickoffTime.From(ForecastScenario.TargetKickoff.AddDays(7))).ShouldSucceed();
        scenario.Target.RecordResult(Make.ScoreOf(1, 0)).ShouldSucceed();

        var report = EvaluationReport.Build(scenario.History, _verdy, [.. AllSubjects(7, 0.1), .. AllSubjects(10, 0.3)]);

        report.Seasons[1].FinishedMatchCount.ShouldBe(3);
        report.Seasons[1].PairedMatchCount.ShouldBe(2);
    }

    [Fact]
    public void Build_PairedSummary_UsesSameMatchesForEverySubject()
    {
        var scenario = ForecastScenario.Create();
        var match7 = AllSubjects(7, 0.1);
        var match10 = AllSubjects(10, 0.3);

        var paired = EvaluationReport.Build(scenario.History, _verdy, [.. match7, .. match10]).Seasons[1].Paired.ShouldNotBeNull();

        paired.Model.ShouldBe(SummaryOf(EvaluationSubject.Model, match7, match10));
        paired.MyPredictionBeforeReveal.ShouldBe(SummaryOf(EvaluationSubject.MyPredictionBeforeReveal, match7, match10));
        paired.MyPredictionFinal.ShouldBe(SummaryOf(EvaluationSubject.MyPredictionFinal, match7, match10));
        paired.UniformBaseline.ShouldBe(BaselineOf(EvaluationSubject.UniformBaseline, match7, match10));
        paired.LeagueFrequencyBaseline.ShouldBe(BaselineOf(EvaluationSubject.LeagueFrequencyBaseline, match7, match10));
    }

    [Fact]
    public void Build_Overall_CombinesPairedMatchesOfAllSeasons()
    {
        // 2024年の ID 4 と、2025年の ID 10
        var scenario = ForecastScenario.Create();
        var match4 = AllSubjects(4, 0.2);
        var match10 = AllSubjects(10, 0.4);

        var report = EvaluationReport.Build(scenario.History, _verdy, [.. match4, .. match10]);

        var overall = report.Overall.ShouldNotBeNull();
        overall.MatchCount.ShouldBe(2);
        overall.Model.ShouldBe(SummaryOf(EvaluationSubject.Model, match4, match10));
        overall.LeagueFrequencyBaseline.ShouldBe(BaselineOf(EvaluationSubject.LeagueFrequencyBaseline, match4, match10));
    }

    [Theory]
    [InlineData(EvaluationSubject.Model)]
    [InlineData(EvaluationSubject.MyPredictionBeforeReveal)]
    [InlineData(EvaluationSubject.MyPredictionFinal)]
    [InlineData(EvaluationSubject.UniformBaseline)]
    [InlineData(EvaluationSubject.LeagueFrequencyBaseline)]
    public void Build_MatchMissingOneSubject_IsNotPaired(EvaluationSubject missing)
    {
        var scenario = ForecastScenario.Create();
        List<MatchEvaluation> rows = [.. AllSubjects(7, 0.1), .. AllSubjects(10, 0.3).Where(r => r.Subject != missing)];

        var report = EvaluationReport.Build(scenario.History, _verdy, rows);

        report.Seasons[1].PairedMatchCount.ShouldBe(1);
        report.Overall.ShouldNotBeNull().Model.ShouldBe(SummaryOf(EvaluationSubject.Model, AllSubjects(7, 0.1)));
    }

    [Fact]
    public void Build_NoPairedMatch_OverallAndSeasonSummariesAreNull()
    {
        // 終わった試合はあるが、比べられる試合がない（「まだない」）。シーズンと試合の数は出す
        var scenario = ForecastScenario.Create();

        var report = EvaluationReport.Build(scenario.History, _verdy, [.. AllSubjects(7, 0.1).Where(r => r.Subject != EvaluationSubject.Model)]);

        report.Overall.ShouldBeNull();
        report.Seasons.Select(s => s.FinishedMatchCount).ShouldBe([3, 2]);
        report.Seasons.ShouldAllBe(s => s.Paired == null && s.PairedMatchCount == 0);
    }

    [Fact]
    public void Build_RowsOfMatchesThatAreNotFinishedVerdyMatches_AreIgnored()
    {
        // ID 2（チーム3 対 チーム5）と ID 13（まだ終わっていない）の結果が残っていても使わない
        var scenario = ForecastScenario.Create();

        var report = EvaluationReport.Build(scenario.History, _verdy, [.. AllSubjects(2, 0.1), .. AllSubjects(13, 0.2)]);

        report.Overall.ShouldBeNull();
        report.Seasons.ShouldAllBe(s => s.PairedMatchCount == 0);
    }

    [Fact]
    public void Build_SeasonWithoutFinishedVerdyMatch_IsNotListed()
    {
        // 終わったヴェルディの試合があるシーズンだけを出す（作業指示書 3-2b-3）。ヴェルディの試合がまだ予定だけなら、
        // ほかのチームの試合が終わっていても、そのシーズンは出さない（ヴェルディが J1 にいない過去のシーズンも同じ）
        var scenario = ForecastScenario.Create();
        scenario.AddFinished("2026", new DateTimeOffset(2026, 3, 1, 5, 0, 0, TimeSpan.Zero), ForecastScenario.Team2, ForecastScenario.Team3, 1, 0);
        scenario.AddScheduled("2026", new DateTimeOffset(2026, 3, 7, 5, 0, 0, TimeSpan.Zero), _verdy, ForecastScenario.Team2);

        var report = EvaluationReport.Build(scenario.History, _verdy, []);

        report.Seasons.Select(s => s.Season).ShouldBe([Make.SeasonOf("2024"), Make.SeasonOf("2025")]);
    }

    [Fact]
    public void Build_NoFinishedVerdyMatch_HasNoSeasons()
    {
        Match[] schedule = [Make.ScheduledMatch(_verdy, ForecastScenario.Team2).WithId(1)];

        var report = EvaluationReport.Build(schedule, _verdy, []);

        report.Seasons.ShouldBeEmpty();
        report.Overall.ShouldBeNull();
    }

    [Fact]
    public void Build_TwoRowsForSameSubject_Throws()
    {
        // データの誤り（DB の一意の制約で起きない）なので、例外の型だけを確かめる（引数の名前は、プログラムの誤りのときだけ確かめる。testing.md）
        var scenario = ForecastScenario.Create();
        List<MatchEvaluation> rows = [.. AllSubjects(7, 0.1), Row(7, EvaluationSubject.Model, 0.5)];

        Should.Throw<ArgumentException>(() => EvaluationReport.Build(scenario.History, _verdy, rows));
    }

    // 5つの対象の行（値は作り物。対象ごとに少しずつ変える）
    private static List<MatchEvaluation> AllSubjects(int matchId, double rps) =>
        [.. _allSubjects.Select((subject, i) => Row(matchId, subject, rps + (i * 0.01)))];

    private static MatchEvaluation Row(int matchId, EvaluationSubject subject, double rps)
    {
        var isBaseline = subject is EvaluationSubject.UniformBaseline or EvaluationSubject.LeagueFrequencyBaseline;
        var evaluation = new PredictionEvaluation(
            new ForecastScores(rps, rps * 2, rps * 3, Hit: rps < 0.25),
            isBaseline ? null : new PredictedScoreResult(ExactScore: rps < 0.15, GoalDifference: rps < 0.35));
        return new MatchEvaluation(new MatchId(matchId), subject, evaluation, Forecast: null);
    }

    private static EvaluationSummary SummaryOf(EvaluationSubject subject, params List<MatchEvaluation>[] matches) =>
        EvaluationSummary.From([.. matches.Select(m => m.Single(r => r.Subject == subject).Evaluation)]).ShouldSucceed();

    private static BaselineSummary BaselineOf(EvaluationSubject subject, params List<MatchEvaluation>[] matches)
    {
        var scores = matches.Select(m => m.Single(r => r.Subject == subject).Evaluation.Outcome).ToList();
        return new BaselineSummary(scores.Average(s => s.Rps), scores.Average(s => s.Brier), scores.Average(s => s.LogLoss));
    }
}
