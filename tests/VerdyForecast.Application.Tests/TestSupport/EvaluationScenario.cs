using VerdyForecast.Application.Predictions;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Tests.TestSupport;

/// <summary>
/// 答え合わせのテスト用の日程（値はすべて作り物）。ScheduleScenario（2026-27）の前に、2025-26 シーズンの終わった試合を入れる
/// （Elo の計算を 2025-26 から始めるので、2026-27 の予想は慣らしのシーズンの予想ではなく、2026-27 にはリーグ平均の頻度も出る）。
/// 2025-26: ヴェルディ 1-0 相手（ID 101、2月7日）、ほかのチーム 2-2 チーム4（ID 102）、相手 2-1 ほかのチーム（ID 103）、チーム4 0-1 ヴェルディ（ID 104、3月14日）。
/// 2026-27 のリーグ平均の頻度は、ホーム勝ち 2/4、引き分け 1/4、アウェイ勝ち 1/4。
/// </summary>
internal static class EvaluationScenario
{
    public const string PreviousSeason = "2025-26";

    /// <summary>2025-26 と 2026-27 の日程（時計は、次の試合（ID 10）のキックオフの1日前）。</summary>
    public static Harness Create()
    {
        var harness = new Harness();
        AddPreviousSeason(harness);
        ScheduleScenario.Seed(harness);
        return harness;
    }

    /// <summary>2025-26 の終わった試合を足す（慣らしのシーズンにするため。あとから取り込んだときのテストにも使う）。</summary>
    public static void AddPreviousSeason(Harness harness)
    {
        harness.SeedMatch(101, new DateTimeOffset(2026, 2, 7, 5, 0, 0, TimeSpan.Zero), Harness.Verdy, Harness.Opponent, (1, 0), PreviousSeason);
        harness.SeedMatch(102, new DateTimeOffset(2026, 2, 14, 5, 0, 0, TimeSpan.Zero), Harness.OtherTeam, ScheduleScenario.Team4, (2, 2), PreviousSeason);
        harness.SeedMatch(103, new DateTimeOffset(2026, 3, 7, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.OtherTeam, (2, 1), PreviousSeason);
        harness.SeedMatch(104, new DateTimeOffset(2026, 3, 14, 5, 0, 0, TimeSpan.Zero), ScheduleScenario.Team4, Harness.Verdy, (0, 1), PreviousSeason);
    }

    /// <summary>
    /// 次の試合（ID 10）を、キックオフの1日前に自分の予想（勝ち 2-1、％なし）を入れて、モデルの予想を作ってから、スコアの試合にする
    /// （時計は、キックオフの3時間後に進める）。predict が false なら、自分の予想は入れない。
    /// </summary>
    public static async Task PlayNextMatchAsync(Harness harness, int homeGoals, int awayGoals, bool predict = true)
    {
        var ct = TestContext.Current.CancellationToken;
        if (predict)
        {
            var command = new SaveMyPredictionCommand(ScheduleScenario.NextMatchId, TeamOutcome.Win, 2, 1, null, null, null);
            (await harness.SaveMyPrediction().ExecuteAsync(command, ct)).ShouldSucceed();
        }

        (await harness.UpdateForecast().ExecuteAsync(ct)).ShouldSucceed().Forecast.ShouldNotBeNull().MatchId.ShouldBe(ScheduleScenario.NextMatchId);
        FinishNextMatch(harness, homeGoals, awayGoals);
    }

    /// <summary>次の試合（ID 10）の結果を記録する（時計は、キックオフの3時間後に進める）。</summary>
    public static void FinishNextMatch(Harness harness, int homeGoals, int awayGoals)
    {
        harness.SetClockToKickoff(3 * 3600);
        NextMatch(harness).RecordResult(Score.Create(homeGoals, awayGoals).ShouldSucceed()).ShouldSucceed();
    }

    public static Match NextMatch(Harness harness) => harness.Matches.Items.Single(m => m.Id == ScheduleScenario.NextMatchId);
}
