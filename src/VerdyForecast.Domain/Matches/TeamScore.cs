using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Matches;

/// <summary>あるチームから見たスコア（自分の予想スコアは、ヴェルディから見たこの向き）。</summary>
public sealed record TeamScore
{
    private TeamScore(int goalsFor, int goalsAgainst)
    {
        GoalsFor = goalsFor;
        GoalsAgainst = goalsAgainst;
    }

    /// <summary>そのチームの得点。</summary>
    public int GoalsFor { get; }

    /// <summary>相手の得点。</summary>
    public int GoalsAgainst { get; }

    public TeamOutcome Outcome => GoalsFor.CompareTo(GoalsAgainst) switch
    {
        > 0 => TeamOutcome.Win,
        0 => TeamOutcome.Draw,
        _ => TeamOutcome.Loss,
    };

    public static Result<TeamScore> Create(int goalsFor, int goalsAgainst) =>
        goalsFor < 0 || goalsAgainst < 0
            ? Result.Failure<TeamScore>(MatchErrors.NegativeGoals)
            : Result.Success(new TeamScore(goalsFor, goalsAgainst));

    // すでに検証済みの値から作る（Score を、チームから見た向きに直すときだけ使う）
    internal static TeamScore FromValid(int goalsFor, int goalsAgainst) => new(goalsFor, goalsAgainst);
}
