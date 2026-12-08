using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Snapshots;

/// <summary>
/// 学習用のスナップショットを書き出す（作業指示書 4-2b。自分が頼んだときに呼ぶ。入口は 5 章と 6 章）。
/// <list type="bullet">
/// <item>入れるのは終わった試合のものだけ（脅威モデルの T11。API が自分の予想なしでモデルの予想を見せる条件と同じ）。終わった試合を先に選び、
/// その試合の分だけを読む（終わっていない試合の予想、自分の予想、レビューは読まない。答え合わせの結果だけは一覧で読むので、終わった試合で選ぶ）。</item>
/// <item>試合は全チームのもの（analysis/ での係数の検証のため）。モデルの予想、自分の予想、答え合わせ、レビューは、ヴェルディの試合だけにある。</item>
/// <item>モデルの予想は、答え合わせに使うもの（<see cref="Forecast.LatestBefore"/>）を、Elo の慣らしのシーズンの予想かと一緒に入れる。
/// 自分の予想は、見る前と最後の2つの版を、答え合わせと同じ選び方で入れる。入れるのは、答え合わせに使える版（<see cref="Evaluator.IsBeforeKickoff"/>。
/// 入れた日時とその版の中身にした日時が、どちらも今のキックオフより前。脅威モデルの T10）だけ。メモの本文は入れない（自分が決定）。</item>
/// <item>読むだけで、DB には書き込まない（<see cref="IUnitOfWork"/> を持たない。ArchitectureTests の SnapshotExportTests）。
/// 書き出しは <see cref="ISnapshotStore"/> が、Blob と記録にすぐに保存する。</item>
/// </list>
/// 終わった試合がまだないときは <see cref="ApplicationErrors.NothingToExport"/>。終わった試合があるのにヴェルディのチームが見つからないのは、
/// 設定の誤りなので失敗にする（ほかのユースケースと同じ）。名簿、タグのマスタ、チームの一覧にない ID は、データかプログラムの誤りなので例外。
/// </summary>
public sealed class ExportSnapshot(
    IMatchRepository matches,
    ITeamRepository teams,
    IForecastRepository forecasts,
    IMyPredictionRepository predictions,
    IEvaluationRepository evaluations,
    IMatchReviewRepository reviews,
    IPlayerRepository players,
    ITagRepository tags,
    ISnapshotStore store,
    VerdyTeamSettings verdyTeam,
    TimeProvider clock)
{
    /// <summary>書き出して、保存した記録を返す。</summary>
    public async Task<Result<SnapshotRecord>> ExecuteAsync(CancellationToken cancellationToken)
    {
        var finished = (await matches.ListAsync(cancellationToken))
            .Where(m => m.Status == MatchStatus.Finished)
            .OrderBy(m => m.Kickoff.Utc)
            .ThenBy(m => m.Id.Value)
            .ToList();
        if (finished.Count == 0)
        {
            return Result.Failure<SnapshotRecord>(ApplicationErrors.NothingToExport);
        }

        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<SnapshotRecord>(ApplicationErrors.VerdyNotRegistered);
        }

        var createdAt = clock.GetUtcNow();
        var verdyMatches = VerdyMatchEvaluation.TargetsOf(finished, verdyTeamId.Value);
        var verdyMatchIds = verdyMatches.Select(m => m.Id).ToList();
        var teamsById = (await teams.ListAsync(cancellationToken)).ToDictionary(t => t.Id);
        var predictionsByMatch = (await predictions.ListByMatchesAsync(verdyMatchIds, cancellationToken)).ToDictionary(p => p.MatchId);
        var reviewsByMatch = (await reviews.ListByMatchesAsync(verdyMatchIds, cancellationToken)).ToDictionary(r => r.MatchId);
        var evaluationsByMatch = (await evaluations.ListAsync(cancellationToken)).ToLookup(e => e.MatchId);
        var playersById = (await players.ListAsync(cancellationToken)).ToDictionary(p => p.Id);
        var tagsById = (await tags.ListAsync(cancellationToken)).ToDictionary(t => t.Id);

        var forecastRows = new List<SnapshotForecast>();
        foreach (var match in verdyMatches)
        {
            if (Forecast.LatestBefore(match, await forecasts.ListByMatchAsync(match.Id, cancellationToken)) is { } forecast)
            {
                forecastRows.Add(new SnapshotForecast(forecast, forecast.IsBurnInFor(match)));
            }
        }

        var reviewed = verdyMatches.Select(m => reviewsByMatch.GetValueOrDefault(m.Id)).OfType<MatchReview>().ToList();
        var snapshot = new Snapshot(
            createdAt,
            [.. finished.Select(m => MatchRow(m, teamsById, verdyTeamId.Value))],
            forecastRows,
            [.. verdyMatches.SelectMany(m => PredictionRows(m, predictionsByMatch.GetValueOrDefault(m.Id)))],
            [.. verdyMatches.SelectMany(m => evaluationsByMatch[m.Id].OrderBy(e => e.Subject))],
            [.. reviewed.SelectMany(r => PlayerRows(r, playersById))],
            [.. reviewed.SelectMany(r => TagRows(r, tagsById))],
            [.. reviewed.SelectMany(StatsRows)]);

        return Result.Success(await store.SaveAsync(snapshot, cancellationToken));
    }

    private static SnapshotMatch MatchRow(Match match, Dictionary<TeamId, Team> teamsById, TeamId verdyTeamId) =>
        new(
            match.Id,
            match.Season,
            match.Kickoff.Utc,
            match.HomeTeamId,
            TeamOf(teamsById, match.HomeTeamId).Name,
            match.AwayTeamId,
            TeamOf(teamsById, match.AwayTeamId).Name,
            match.Score ?? throw new InvalidOperationException("終わった試合にスコアがありません: " + match.Id.Value),
            match.WasSuspended,
            match.SideOf(verdyTeamId));

    // 見る前の版は、答え合わせと同じく、見せたときの写し（見せていなければ、最後の予想と同じ値）。
    // 答え合わせと同じく、今のキックオフより前の版だけを入れる（キックオフが取り込みで早まったとき、キックオフのあとに変えた版を学習に使わない）
    private static IEnumerable<SnapshotMyPrediction> PredictionRows(Match match, MyPrediction? prediction)
    {
        if (prediction is null)
        {
            yield break;
        }

        var before = prediction.SnapshotAtModelReveal;
        if (Evaluator.IsBeforeKickoff(prediction, MyPredictionVersion.BeforeModelReveal, match))
        {
            yield return new SnapshotMyPrediction(
                prediction.MatchId,
                MyPredictionVersion.BeforeModelReveal,
                before?.Choice ?? prediction.Choice,
                before?.PredictedScore ?? prediction.PredictedScore,
                before is null ? prediction.Percentages : before.Percentages,
                before?.EvaluationPercentages ?? prediction.EvaluationPercentages,
                before?.EvaluationSource ?? prediction.EvaluationSource,
                before?.UpdatedAt ?? prediction.UpdatedAt,
                prediction.EnteredAt,
                prediction.ModelRevealedAt);
        }

        if (Evaluator.IsBeforeKickoff(prediction, MyPredictionVersion.Final, match))
        {
            yield return new SnapshotMyPrediction(
                prediction.MatchId,
                MyPredictionVersion.Final,
                prediction.Choice,
                prediction.PredictedScore,
                prediction.Percentages,
                prediction.EvaluationPercentages,
                prediction.EvaluationSource,
                prediction.UpdatedAt,
                prediction.EnteredAt,
                prediction.ModelRevealedAt);
        }
    }

    // 名簿の選手は消さない（在籍中でなくするだけ）ので、名簿にないのは、データかプログラムの誤り
    private static IEnumerable<SnapshotPlayerReview> PlayerRows(MatchReview review, Dictionary<PlayerId, Player> playersById) =>
        review.Appearances
            .OrderBy(a => a.PlayerId.Value)
            .Select(appearance =>
            {
                var player = playersById.GetValueOrDefault(appearance.PlayerId)
                    ?? throw new InvalidOperationException("レビューの選手が、選手名簿にありません: " + appearance.PlayerId.Value);
                return new SnapshotPlayerReview(
                    review.MatchId,
                    player.Id,
                    player.Name,
                    player.Position,
                    appearance,
                    review.Ratings.SingleOrDefault(r => r.PlayerId == appearance.PlayerId),
                    review.Mvp is { } mvp && mvp.PlayerId == appearance.PlayerId ? mvp : null);
            });

    // タグも消さない（使用中でなくするだけ）
    private static IEnumerable<SnapshotReviewTag> TagRows(MatchReview review, Dictionary<TagId, Tag> tagsById) =>
        review.Tags
            .OrderBy(t => t.TagId.Value)
            .Select(reviewTag =>
            {
                var tag = tagsById.GetValueOrDefault(reviewTag.TagId)
                    ?? throw new InvalidOperationException("レビューのタグが、タグのマスタにありません: " + reviewTag.TagId.Value);
                return new SnapshotReviewTag(review.MatchId, tag.Id, tag.Name, tag.Kind, reviewTag.Source);
            });

    private static IEnumerable<SnapshotTeamStats> StatsRows(MatchReview review) =>
        review.Stats is { } stats
            ? [new SnapshotTeamStats(review.MatchId, IsVerdy: true, stats.Verdy), new SnapshotTeamStats(review.MatchId, IsVerdy: false, stats.Opponent)]
            : [];

    private static Team TeamOf(Dictionary<TeamId, Team> teamsById, TeamId id) =>
        teamsById.GetValueOrDefault(id) ?? throw new InvalidOperationException("試合のチームが、チームの一覧にありません: " + id.Value);
}
