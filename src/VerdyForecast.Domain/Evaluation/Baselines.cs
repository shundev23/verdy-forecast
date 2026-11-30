using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Domain.Evaluation;

/// <summary>
/// 比べる相手（評価手順書 9.2）。モデルがこの2つに勝てないときは、画面のモデルの予想に「参考値」と書いて、モデルを見直す。
/// </summary>
public static class Baselines
{
    /// <summary>いつも勝ち・分け・負けを 1/3 ずつにする。</summary>
    public static MatchOutcomeProbabilities Uniform { get; } = MatchOutcomeProbabilities.FromValid(1.0 / 3, 1.0 / 3, 1.0 / 3);

    /// <summary>
    /// 過去の試合の、ホーム勝ち・引き分け・アウェイ勝ちの割合。
    /// 渡すのは、評価するシーズンより前の結果だけ（データリーケージの防止。選ぶのは呼ぶ側）。
    /// </summary>
    public static Result<MatchOutcomeProbabilities> LeagueFrequency(IReadOnlyCollection<MatchOutcome> pastResults)
    {
        ArgumentNullException.ThrowIfNull(pastResults);
        if (pastResults.Count == 0)
        {
            return Result.Failure<MatchOutcomeProbabilities>(EvaluationErrors.NoPastResults);
        }

        int homeWins = 0, draws = 0, awayWins = 0;
        foreach (var result in pastResults)
        {
            switch (result)
            {
                case MatchOutcome.HomeWin:
                    homeWins++;
                    break;
                case MatchOutcome.Draw:
                    draws++;
                    break;
                case MatchOutcome.AwayWin:
                    awayWins++;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(pastResults), result, "定義されていない結果が入っています。");
            }
        }

        double total = pastResults.Count;
        return Result.Success(MatchOutcomeProbabilities.FromValid(homeWins / total, draws / total, awayWins / total));
    }

    /// <summary>
    /// そのシーズンの試合の答え合わせに使う、リーグ平均の頻度（作業指示書の 3-2b と 3-2b-2 の方針で決めたこと）。
    /// 使うのは、終わった試合のうち、そのシーズンの最初の試合の3時間前（<see cref="MatchForecaster.ResultAvailableAfter"/>）までに
    /// 始まったものだけ。シーズンの順番は Elo の計算と同じく最初の試合の日時の順なので、これは「前のシーズンまで」の試合と同じになり、
    /// 日程の誤りで、あとの日付の試合が前のシーズンに入っていても混ざらない。シーズンの中では、どの試合でも同じ値になる。
    /// season は、schedule の試合のシーズンのどれか（ないときはプログラムの誤り）。前のシーズンの結果がなければ <see cref="EvaluationErrors.NoPastResults"/>。
    /// </summary>
    public static Result<MatchOutcomeProbabilities> LeagueFrequencyFor(Season season, IReadOnlyCollection<Match> schedule)
    {
        ArgumentNullException.ThrowIfNull(season);
        ArgumentNullException.ThrowIfNull(schedule);

        var target = EloReplay.SeasonsOf(schedule).FirstOrDefault(s => s.Season == season)
            ?? throw new ArgumentException("日程にないシーズンです。", nameof(season));
        var cutoff = target.FirstKickoff - MatchForecaster.ResultAvailableAfter;
        List<MatchOutcome> pastResults = [.. schedule
            .Where(m => m.Score is not null && m.Kickoff.Utc <= cutoff)
            .Select(m => m.Score!.Outcome)];
        return LeagueFrequency(pastResults);
    }
}
