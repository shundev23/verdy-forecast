using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Evaluation;
using VerdyForecast.Application.Forecasts;
using VerdyForecast.Application.MatchResults;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.PostMatch;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Application.Ratings;
using VerdyForecast.Application.Snapshots;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

/// <summary>
/// モデルの予想と答え合わせのユースケースを、1つのスコープのポートで組み立てる（本番の入口と同じく、1回の実行を1つのスコープで動かす）。
/// 保存は <see cref="UnitOfWork"/>（保存の回数を数える。どのユースケースも同じものを使う）。
/// </summary>
internal sealed class ModelUseCases(AsyncServiceScope scope, VerdyTeamSettings verdyTeam, TimeProvider clock)
{
    public CountingUnitOfWork UnitOfWork { get; } = new(scope.ServiceProvider.GetRequiredService<IUnitOfWork>());

    public UpdateForecast UpdateForecast =>
        new(Get<IMatchRepository>(), Get<ITeamRepository>(), Get<IModelVersionRepository>(), Get<IForecastRepository>(), UnitOfWork, verdyTeam, clock);

    public RecalculateRatings RecalculateRatings =>
        new(Get<IMatchRepository>(), Get<IModelVersionRepository>(), Get<ITeamRatingRepository>(), UnitOfWork, clock);

    public EvaluateMatches EvaluateMatches =>
        new(Get<IMatchRepository>(), Get<ITeamRepository>(), Get<IForecastRepository>(), Get<IMyPredictionRepository>(), Get<IEvaluationRepository>(), UnitOfWork, verdyTeam);

    public RevealModelForecast RevealModelForecast =>
        new(
            Get<IMatchRepository>(),
            Get<ITeamRepository>(),
            Get<IMyPredictionRepository>(),
            Get<IForecastRepository>(),
            Get<IModelVersionRepository>(),
            UpdateForecast,
            UnitOfWork,
            verdyTeam,
            clock);

    public SaveMyPrediction SaveMyPrediction =>
        new(Get<IMatchRepository>(), Get<ITeamRepository>(), Get<IMyPredictionRepository>(), Get<IAuditLog>(), UnitOfWork, verdyTeam, clock);

    public ExportSnapshot ExportSnapshot =>
        new(
            Get<IMatchRepository>(),
            Get<ITeamRepository>(),
            Get<IForecastRepository>(),
            Get<IMyPredictionRepository>(),
            Get<IEvaluationRepository>(),
            Get<IMatchReviewRepository>(),
            Get<IPlayerRepository>(),
            Get<ITagRepository>(),
            Get<ISnapshotStore>(),
            verdyTeam,
            clock);

    public ImportSeason ImportSeason(StubMatchResultSource source) =>
        new(source, Get<IRawDataStore>(), Get<IFetchLog>(), Get<IMatchRepository>(), Get<ITeamRepository>(), UnitOfWork, new MatchResultSourceSettings(source.Name), clock);

    public SyncSeason SyncSeason(StubMatchResultSource source) =>
        new(ImportSeason(source), RecalculateRatings, UpdateForecast, EvaluateMatches, Get<ITeamRepository>(), UnitOfWork, verdyTeam);

    public ProcessMatchEvent ProcessMatchEvent(StubMatchResultSource source, IEventPublisher publisher) =>
        new(
            Get<IProcessedMessageStore>(),
            publisher,
            Get<IMatchRepository>(),
            Get<ITeamRepository>(),
            Get<IFetchLog>(),
            ImportSeason(source),
            RecalculateRatings,
            UpdateForecast,
            EvaluateMatches,
            UnitOfWork,
            new MatchResultSourceSettings(source.Name),
            verdyTeam,
            clock);

    /// <summary>
    /// ユースケースのあとに、DbContext に残った保存していない変更を保存して、書いた行の数を返す（0 なら、ユースケースは保存しなかった変更を
    /// 何も残していない。「変わらない」ときに、読んだエンティティを変えていないことと、保存し直しで SQL が出ないことを確かめるため）。
    /// </summary>
    public Task<int> SaveLeftOverChangesAsync() => Get<VerdyForecastDbContext>().SaveChangesAsync(TestContext.Current.CancellationToken);

    private T Get<T>()
        where T : notnull => scope.ServiceProvider.GetRequiredService<T>();
}

/// <summary>試合後の処理のメッセージを送る作り物（送ったメッセージを残す。送るときに確かめることを差し込める）。</summary>
internal sealed class RecordingPublisher(Func<MatchEventMessage, Task>? onPublish = null) : IEventPublisher
{
    public List<MatchEventMessage> Published { get; } = [];

    public async Task PublishAsync(MatchEventMessage message, CancellationToken cancellationToken)
    {
        if (onPublish is not null)
        {
            await onPublish(message);
        }

        Published.Add(message);
    }
}
