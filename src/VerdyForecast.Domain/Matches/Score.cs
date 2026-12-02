using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Matches;

/// <summary>
/// ホームから見たスコア（90分）。PK 戦の結果は含めない（作業指示書 D4）。取り込んだ試合結果と、モデルのスコアの分布のマス（ScoreProbability。0〜10点）に使う。
/// 取り込んだ試合結果は、各チーム20点まで（作業指示書 D10）。現実の J1 の得点より十分大きく、取得元の値の誤りだけを止める
/// （止めないと、Elo の得点差の補正でレーティングが大きく狂い、そのあとの予想すべてに残るため）。
/// 自分の予想スコアの上限は、別に決めている（<see cref="Predictions.MyPrediction.MaxGoals"/>）。
/// </summary>
public sealed record Score
{
    public const int MaxGoals = 20;

    private Score(int home, int away)
    {
        Home = home;
        Away = away;
    }

    public int Home { get; }

    public int Away { get; }

    public MatchOutcome Outcome => Home.CompareTo(Away) switch
    {
        > 0 => MatchOutcome.HomeWin,
        0 => MatchOutcome.Draw,
        _ => MatchOutcome.AwayWin,
    };

    public static Result<Score> Create(int home, int away)
    {
        if (home < 0 || away < 0)
        {
            return Result.Failure<Score>(MatchErrors.NegativeGoals);
        }

        return home > MaxGoals || away > MaxGoals
            ? Result.Failure<Score>(MatchErrors.TooManyGoals)
            : Result.Success(new Score(home, away));
    }

    /// <summary>指定した側のチームから見たスコアに直す。</summary>
    public TeamScore ToTeamScore(Side side)
    {
        Guard.Defined(side);
        return side == Side.Home ? TeamScore.FromValid(Home, Away) : TeamScore.FromValid(Away, Home);
    }

    // 範囲の分かっている値から作る（モデルのスコアの分布のマス。0〜10点）
    internal static Score FromValid(int home, int away) => new(home, away);
}
