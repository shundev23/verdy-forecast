using VerdyForecast.Application.Common;
using VerdyForecast.Application.Forecasts;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Predictions;

/// <summary>モデルの予想を見せられなかった理由（見せた記録は何も残していない）。</summary>
public enum RevealUnavailableReason
{
    /// <summary>キックオフ前だが、今のヴェルディの次の試合ではない（画面を開いたあとに日程が変わったなど。画面 S1 を読み直す）</summary>
    NotNextMatch,

    /// <summary>延期中の試合（日時が決まって次の試合になれば、見られる）</summary>
    Postponed,

    /// <summary>その試合に使えるモデルのバージョンがない（4-7 で、まだ登録していない）</summary>
    NoModelVersion,

    /// <summary>予想を作っている間に、キックオフになった（キックオフのあとに作った予想は使わない）</summary>
    KickoffReached,

    /// <summary>キックオフのあとで、キックオフより前に作った予想がない（あとから作ることはしない）</summary>
    NoForecast,
}

/// <summary>ヴェルディから見たスコア1つと、その確率。</summary>
/// <param name="Score">スコア（ヴェルディの得点、相手の得点）。</param>
/// <param name="Probability">そのスコアになる確率。</param>
public sealed record VerdyScoreProbability(TeamScore Score, double Probability);

/// <summary>見せるモデルの予想（ヴェルディから見た向き）。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="Kickoff">今のキックオフの日時（UTC。画面を開いたときから変わっていないかを、画面で確かめられるように返す）。</param>
/// <param name="VerdySide">ヴェルディが、ホームとアウェイのどちらか。</param>
/// <param name="Probabilities">ヴェルディから見た、勝ち・分け・負けの確率。</param>
/// <param name="TopScores">
/// 確率の高いスコアを、高い順に5つ（ヴェルディの得点、相手の得点の向き）。最初のものが、答え合わせでのモデルの予想スコア。
/// </param>
/// <param name="ModelVersionName">予想に使ったモデルのバージョン。</param>
/// <param name="IsReferenceOnly">
/// 「参考値」か。予想に使ったバージョンが、過去のシーズンの検証で2つのベースラインに勝てなかったときに true（評価手順書 9.2。画面は 6-3）。
/// </param>
/// <param name="IsBurnIn">
/// Elo の慣らしのシーズンの予想か（Elo を 1500 から始めたばかりで、答え合わせでモデルの評価に使わない。作業指示書 D4。画面での見せ方は 6-3）。
/// </param>
/// <param name="CreatedAt">予想を作った日時（UTC）。</param>
/// <param name="DataAsOf">材料に使ったデータの時点（UTC）。</param>
/// <param name="ModelRevealedAt">
/// モデルの予想を初めて見せた日時（UTC。2回目以降も、初めての日時のまま）。自分の予想がない終了した試合では、何も記録しないので null。
/// </param>
public sealed record RevealedForecast(
    MatchId MatchId,
    DateTimeOffset Kickoff,
    Side VerdySide,
    TeamOutcomeProbabilities Probabilities,
    IReadOnlyList<VerdyScoreProbability> TopScores,
    Name ModelVersionName,
    bool IsReferenceOnly,
    bool IsBurnIn,
    DateTimeOffset CreatedAt,
    DateTimeOffset DataAsOf,
    DateTimeOffset? ModelRevealedAt);

/// <summary>「モデルの予想を見る」操作の結果。見せたときは Forecast、見せられなかったときは UnavailableReason（どちらか一方だけ）。</summary>
/// <param name="Forecast">見せた予想。見せられなかったときは null。</param>
/// <param name="UnavailableReason">見せられなかった理由。見せたときは null。</param>
public sealed record ModelForecastReveal(RevealedForecast? Forecast, RevealUnavailableReason? UnavailableReason);

/// <summary>
/// 「モデルの予想を見る」操作（画面 S1。終了した試合は S3 か S5 から。作業指示書 3-2b-2、3-2d、脅威モデルの T11）。
/// その試合の自分の予想がなければ、モデルの予想は返さない。
/// ただし、状態が「終了」の試合は、自分の予想がなくても見せ、そのときは何も記録しない（もう予想を入れられず、延期や日時の決め直しにも戻らないため。
/// 「キックオフを過ぎた」では決めない。延期した試合は、日時を決め直すと予想を変えられるようになるため。作業指示書 3-2d）。
/// 予想を実際に返すときだけ、初めて見せた日時と、そのときの予想の写しを記録する（2回目以降は記録を変えない）。
/// 初めて見せたことは、監査ログに入れない（日時を一度だけ記録して変えないので、その日時が記録になる。T14）。
/// 見せる試合（作業指示書の 3-2b-2 の方針で決めたこと）:
/// キックオフ前は、今のヴェルディの次の試合だけ。次の試合でなくなった試合と延期中の試合は、何も記録せずに「見せられない」と返す
/// （古い画面から押して見たことになると、取り消せないため）。予想がまだないときは、その場で作って（予想を作り直す段階）、記録と一緒に1回で保存する。
/// キックオフのあと（終わった試合も）は、予想はもう変えられないので、キックオフより前に作った最後の予想があれば見せる（作り直さない）。
/// 予想を作る段階がデータの誤り（Elo の計算の順番など）で失敗したときは、何も記録せずに、その失敗を返す
/// （API では、入力の誤りではなく、サーバー側のデータの誤りとして扱う。作業指示書 5-5）。
/// 保存は、変えたとき（予想を足したか、初めて見せた）だけ1回。
/// </summary>
public sealed class RevealModelForecast(
    IMatchRepository matches,
    ITeamRepository teams,
    IMyPredictionRepository predictions,
    IForecastRepository forecasts,
    IModelVersionRepository modelVersions,
    UpdateForecast updateForecast,
    IUnitOfWork unitOfWork,
    VerdyTeamSettings verdyTeam,
    TimeProvider clock)
{
    /// <summary>確率の高いスコアを返す数。</summary>
    public const int TopScoreCount = 5;

    public async Task<Result<ModelForecastReveal>> ExecuteAsync(MatchId matchId, CancellationToken cancellationToken)
    {
        var match = await matches.FindAsync(matchId, cancellationToken);
        if (match is null)
        {
            return Result.Failure<ModelForecastReveal>(ApplicationErrors.MatchNotFound);
        }

        // 自分の予想がなければ、モデルの予想は返さない（T11）。予想を作るより前に確かめる。
        // 終了した試合だけは、自分の予想がなくても見せる（このあとは、キックオフのあとの扱いになり、予想を作ることもない。3-2d）
        var prediction = await predictions.FindByMatchAsync(match.Id, cancellationToken);
        if (prediction is null && match.Status != MatchStatus.Finished)
        {
            return Result.Failure<ModelForecastReveal>(ApplicationErrors.PredictionNotFound);
        }

        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<ModelForecastReveal>(ApplicationErrors.VerdyNotRegistered);
        }

        // 予想はヴェルディの試合にしか入れられないが、ヴェルディのチームを取り込み直したときなどに食い違うことがある。
        // 自分の予想がない終了した試合では、ヴェルディ以外の試合も、ここで断る（モデルの予想は、ヴェルディの試合にしか作らない）
        var verdySide = match.SideOf(verdyTeamId.Value);
        if (verdySide is null)
        {
            return Result.Failure<ModelForecastReveal>(PredictionErrors.NotVerdyMatch);
        }

        var selected = await SelectForecastAsync(match, verdyTeamId.Value, cancellationToken);
        if (selected.IsFailure)
        {
            return Result.Failure<ModelForecastReveal>(selected.Error);
        }

        var (forecast, staged, unavailableReason) = selected.Value;
        if (forecast is null)
        {
            return Result.Success(new ModelForecastReveal(Forecast: null, unavailableReason));
        }

        // 返すものを全部作ってから記録する（予想を実際に返すときだけ記録するため）。
        // バージョンの行は足すだけで消さない（4-7）ので、見つからないのはデータかプログラムの誤り
        var version = (await modelVersions.ListAsync(cancellationToken)).SingleOrDefault(v => v.Name == forecast.ModelVersionName)
            ?? throw new InvalidOperationException("予想に使ったモデルのバージョンが見つかりません: " + forecast.ModelVersionName.Value);
        var probabilities = forecast.Outcomes.ForTeam(verdySide.Value);

        // 分布の順（確率の高い順。同じならホームの得点、アウェイの得点の小さい順）のまま、向きだけ直す
        // （最初のものが、答え合わせでのモデルの予想スコアと同じになるように）
        List<VerdyScoreProbability> topScores = [.. forecast.Distribution.MostLikely(TopScoreCount)
            .Select(s => new VerdyScoreProbability(s.Score.ToTeamScore(verdySide.Value), s.Probability))];
        var isBurnIn = forecast.IsBurnInFor(match);

        // 自分の予想があるときだけ、見せた日時と写しを記録する（自分の予想がない終了した試合では、記録するものがない）
        var firstReveal = prediction is not null && prediction.ModelRevealedAt is null;
        prediction?.RecordModelRevealed(clock);
        if (staged || firstReveal)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result.Success(new ModelForecastReveal(
            new RevealedForecast(
                match.Id,
                match.Kickoff.Utc,
                verdySide.Value,
                probabilities,
                topScores,
                forecast.ModelVersionName,
                IsReferenceOnly: !version.BeatsBaselines,
                isBurnIn,
                forecast.CreatedAt,
                forecast.DataAsOf,
                prediction?.ModelRevealedAt),
            UnavailableReason: null));
    }

    // 見せる予想を選ぶ（なければ、見せられない理由）。Staged は、その場で作った予想を足したか
    private async Task<Result<Selection>> SelectForecastAsync(Match match, TeamId verdy, CancellationToken cancellationToken)
    {
        if (match.Status == MatchStatus.Postponed)
        {
            return Unavailable(RevealUnavailableReason.Postponed);
        }

        var stored = Forecast.LatestBefore(match, await forecasts.ListByMatchAsync(match.Id, cancellationToken));
        var now = clock.GetUtcNow();

        // キックオフのあと: 予想はもう変えられないので、キックオフより前に作った予想があれば見せる（作り直さない）
        if (match.Status == MatchStatus.Finished || now >= match.Kickoff.Utc)
        {
            return stored is null ? Unavailable(RevealUnavailableReason.NoForecast) : Found(stored, staged: false);
        }

        // キックオフ前: 今の次の試合だけ見せる
        var schedule = await matches.ListAsync(cancellationToken);
        if (VerdySchedule.NextMatch(schedule, verdy, now)?.Id != match.Id)
        {
            return Unavailable(RevealUnavailableReason.NotNextMatch);
        }

        if (stored is not null)
        {
            return Found(stored, staged: false);
        }

        // 予想がまだないときは、その場で作る（保存は、見せた記録と一緒に1回で）
        var update = await updateForecast.StageForAsync(match, schedule, cancellationToken);
        if (update.IsFailure)
        {
            return Result.Failure<Selection>(update.Error);
        }

        // 作れなかった理由は、使えるバージョンがないか、作っている間にキックオフになったかのどちらか
        return update.Value.Forecast is { } created
            ? Found(created, staged: update.Value.Outcome == StageOutcome.Changed)
            : Unavailable(update.Value.SkipReason == ForecastSkipReason.NoModelVersion
                ? RevealUnavailableReason.NoModelVersion
                : RevealUnavailableReason.KickoffReached);
    }

    private static Result<Selection> Found(Forecast forecast, bool staged) =>
        Result.Success(new Selection(forecast, staged, UnavailableReason: null));

    private static Result<Selection> Unavailable(RevealUnavailableReason reason) =>
        Result.Success(new Selection(Forecast: null, Staged: false, reason));

    private sealed record Selection(Forecast? Forecast, bool Staged, RevealUnavailableReason? UnavailableReason);
}
