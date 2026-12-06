using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Reviews;

/// <summary>
/// ヴェルディの試合のスタッツ（ヴェルディと相手。作業指示書 3-2）。試合後のレビューの一部として保存する。
/// </summary>
public sealed record MatchStats
{
    public const int PossessionTotal = 100;

    // DB から読み戻すときだけ使う（EF Core が、ここで作ったあとに、両チームの値を入れる。複合型の値は、コンストラクターの引数で受け取れないため）。
    // ほかのコードから呼べないように private のままにする（ArchitectureTests の DomainReadBackConstructorTests）
    private MatchStats()
    {
        Verdy = null!;
        Opponent = null!;
    }

    private MatchStats(TeamMatchStats verdy, TeamMatchStats opponent)
    {
        Verdy = verdy;
        Opponent = opponent;
    }

    public TeamMatchStats Verdy { get; }

    public TeamMatchStats Opponent { get; }

    /// <summary>両チームとも、どの項目も入れていないか。</summary>
    public bool IsEmpty => Verdy == TeamMatchStats.Empty && Opponent == TeamMatchStats.Empty;

    /// <summary>両チームのボール支配率を入れるときは、合計が100%になること。</summary>
    public static Result<MatchStats> Create(TeamMatchStats verdy, TeamMatchStats opponent)
    {
        ArgumentNullException.ThrowIfNull(verdy);
        ArgumentNullException.ThrowIfNull(opponent);

        // どちらかが null なら、合計も null になって確かめない
        if (verdy.PossessionPercent + opponent.PossessionPercent is { } total && total != PossessionTotal)
        {
            return Result.Failure<MatchStats>(ReviewErrors.PossessionNotTotal);
        }

        return Result.Success(new MatchStats(verdy, opponent));
    }
}
