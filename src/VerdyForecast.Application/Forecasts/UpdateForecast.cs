using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Forecasts;

/// <summary>予想を作らなかった理由（ログに出す）。</summary>
public enum ForecastSkipReason
{
    /// <summary>これからのヴェルディの試合（予定の状態で、キックオフが今より後）がない（シーズンオフなど）</summary>
    NoUpcomingMatch,

    /// <summary>その試合に使えるモデルのバージョンがない（4-7 で、まだ登録していない）</summary>
    NoModelVersion,

    /// <summary>
    /// 選んだ試合のキックオフに、予想を作っている間になった（キックオフのあとに作った予想は使わないので、足さない。
    /// 次に呼ばれたときに、その次の試合の予想を作る）
    /// </summary>
    KickoffReached,
}

/// <summary>予想を作り直した結果。</summary>
/// <param name="Outcome">何をしたか。</param>
/// <param name="Forecast">足した予想（Changed のとき）か、材料が同じだった、いちばん新しい予想（Unchanged のとき）。Skipped なら null。</param>
/// <param name="SkipReason">Skipped のときの理由。ほかは null。</param>
public sealed record ForecastUpdate(StageOutcome Outcome, Forecast? Forecast, ForecastSkipReason? SkipReason);

/// <summary>
/// ヴェルディの次の試合の、モデルの予想を作り直す（作業指示書 3-2）。試合後の処理（3-2c）が、レーティングの計算し直しのあとに呼ぶ
/// （日程の取り込みのあとなど、ほかに呼ぶところは 3-2c と 7-2 で決める）。「モデルの予想を見る」操作も、予想がまだないときに呼ぶ（3-2b-2）。
/// モデルのバージョンは、係数の推定の締め切りがキックオフ以前で、いちばん新しいもの（<see cref="ModelVersion.SelectFor"/>）。
/// 材料（モデルのバージョン、両チームの試合前の Elo、期待得点、Elo の計算を始めたシーズン）が、その試合のいちばん新しい予想と同じなら、足さない
/// （同じメッセージが何度届いても、同じ予想が増えないように）。キックオフのあとに作る予想は、画面にも答え合わせにも使わないので、足さない。
/// 試合がまだ1つもない（何も取り込んでいない）ときは、することがない。試合があるのにヴェルディのチームが見つからないのは、
/// 設定の誤り（ヴェルディの取得元での ID の誤り）なので、失敗にする（気づけるように）。
/// </summary>
public sealed class UpdateForecast(
    IMatchRepository matches,
    ITeamRepository teams,
    IModelVersionRepository modelVersions,
    IForecastRepository forecasts,
    IUnitOfWork unitOfWork,
    VerdyTeamSettings verdyTeam,
    TimeProvider clock)
{
    /// <summary>予想を作り直して、足したときだけ保存する。</summary>
    public async Task<Result<ForecastUpdate>> ExecuteAsync(CancellationToken cancellationToken)
    {
        var staged = await StageAsync(cancellationToken);
        if (staged.IsSuccess && staged.Value.Outcome == StageOutcome.Changed)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return staged;
    }

    /// <summary>予想を作り直して足すが、保存はしない（3-2c で、ほかの段階や処理済みの記録と1回で保存するため）。</summary>
    public async Task<Result<ForecastUpdate>> StageAsync(CancellationToken cancellationToken)
    {
        var schedule = await matches.ListAsync(cancellationToken);
        if (schedule.Count == 0)
        {
            return Skipped(ForecastSkipReason.NoUpcomingMatch);
        }

        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<ForecastUpdate>(ApplicationErrors.VerdyNotRegistered);
        }

        var next = VerdySchedule.NextMatch(schedule, verdyTeamId.Value, clock.GetUtcNow());
        if (next is null)
        {
            return Skipped(ForecastSkipReason.NoUpcomingMatch);
        }

        return await StageForAsync(next, schedule, cancellationToken);
    }

    /// <summary>
    /// 呼ぶ側が、ヴェルディの次の試合だと確かめた試合の予想を作り直して足すが、保存はしない
    /// （「モデルの予想を見る」操作で、予想がまだないときに使う。3-2b-2）。schedule は、すべての試合（next も含む）。
    /// 返す理由は、NoModelVersion か KickoffReached だけ。
    /// </summary>
    internal async Task<Result<ForecastUpdate>> StageForAsync(Match next, IReadOnlyList<Match> schedule, CancellationToken cancellationToken)
    {
        var version = ModelVersion.SelectFor(next.Kickoff, await modelVersions.ListAsync(cancellationToken));
        if (version is null)
        {
            return Skipped(ForecastSkipReason.NoModelVersion);
        }

        var created = MatchForecaster.Create(next, schedule, version, clock);
        if (created.IsFailure)
        {
            return Result.Failure<ForecastUpdate>(created.Error);
        }

        // 次の試合を選んでから予想を作るまでの間に、キックオフになったとき（使わない予想なので、足さない）
        var forecast = created.Value;
        if (forecast.CreatedAt >= next.Kickoff.Utc)
        {
            return Skipped(ForecastSkipReason.KickoffReached);
        }

        // 一覧は作った日時の順なので、最後がいちばん新しい
        var existing = await forecasts.ListByMatchAsync(next.Id, cancellationToken);
        var latest = existing.Count == 0 ? null : existing[^1];
        if (latest is not null && HasSameInputs(latest, forecast))
        {
            return Result.Success(new ForecastUpdate(StageOutcome.Unchanged, latest, SkipReason: null));
        }

        await forecasts.AddAsync(forecast, cancellationToken);
        return Result.Success(new ForecastUpdate(StageOutcome.Changed, forecast, SkipReason: null));
    }

    // スコアの分布は、期待得点だけで決まり、期待得点は係数と両チームの試合前の Elo で決まる。
    // バージョンの値は登録したあと変えない決まりだが（4-7）、守られなかったときも気づけるよう、期待得点も比べる（record なので値で比べる）。
    // Elo の計算を始めたシーズンも比べる（答え合わせで慣らしの予想かを決めるので、いちばん新しい予想がいつも今の計算と合うように）
    private static bool HasSameInputs(Forecast latest, Forecast created) =>
        latest.ModelVersionName == created.ModelVersionName
        && latest.HomeRatingBefore == created.HomeRatingBefore
        && latest.AwayRatingBefore == created.AwayRatingBefore
        && latest.ExpectedGoals == created.ExpectedGoals
        && latest.EloStartSeason == created.EloStartSeason;

    private static Result<ForecastUpdate> Skipped(ForecastSkipReason reason) =>
        Result.Success(new ForecastUpdate(StageOutcome.Skipped, Forecast: null, reason));
}
