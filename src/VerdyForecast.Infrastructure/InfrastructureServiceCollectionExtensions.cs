using Azure.Core;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Infrastructure.Persistence;
using VerdyForecast.Infrastructure.Persistence.Repositories;
using VerdyForecast.Infrastructure.Storage;

namespace VerdyForecast.Infrastructure;

/// <summary>Infrastructure のポートの実装を、DI に登録する（Api と Functions の Program.cs から呼ぶ）。</summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// SQL Server（EF Core）のポートの実装を登録する。接続文字列の読み込み（設定と秘密情報）は 4-5 で作る。
    /// DbContext と、それを使うポートは、DI のスコープごとに1つ。1つのスコープで呼ぶ書き込みのユースケースは1つだけにする
    /// （保存しなかった変更がスコープに残り、次の保存で一緒に保存されるため。続けて複数を呼ぶ入口は、ユースケースごとにスコープを作る）。
    /// </summary>
    public static IServiceCollection AddVerdyForecastSql(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // 工場（取得を試した記録が、別の DbContext ですぐに保存するため）と、スコープごとの DbContext の両方を登録する
        services.AddDbContextFactory<VerdyForecastDbContext>(options => SqlServerSetup.Configure(options, connectionString));
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<ITeamRepository, TeamRepository>();
        services.AddScoped<IMatchRepository, MatchRepository>();
        services.AddScoped<IPlayerRepository, PlayerRepository>();
        services.AddScoped<ITagRepository, TagRepository>();
        services.AddScoped<IMyPredictionRepository, MyPredictionRepository>();
        services.AddScoped<IMatchReviewRepository, MatchReviewRepository>();
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<IModelVersionRepository, ModelVersionRepository>();
        services.AddScoped<IForecastRepository, ForecastRepository>();
        services.AddScoped<ITeamRatingRepository, TeamRatingRepository>();
        services.AddScoped<IEvaluationRepository, EvaluationRepository>();
        services.AddScoped<IProcessedMessageStore, ProcessedMessageStore>();

        // 記録を足すポートと読むだけのポートは、同じインスタンス（作業指示書 3-2d の 4-1 への申し送り）
        services.AddScoped<FetchLog>();
        services.AddScoped<IFetchLog>(provider => provider.GetRequiredService<FetchLog>());
        services.AddScoped<IFetchLogReader>(provider => provider.GetRequiredService<FetchLog>());
        return services;
    }

    /// <summary>
    /// Blob Storage のポートの実装（取得データの原本と、学習用のスナップショット。作業指示書 4-2a、4-2b）を登録する。
    /// <see cref="AddVerdyForecastSql"/> のあとに呼ぶ（原本とスナップショットの記録を、SQL の工場で作る DbContext で保存するため）。
    /// 本番は、マネージド ID の資格情報でつなぐ（共有キーと接続文字列は使わない。security.md の A02、脅威モデルの T24）。URI と資格情報の読み込みは 4-5 で作る。コンテナは作らない（本番は Bicep で作る）。
    /// </summary>
    /// <param name="services">登録先。</param>
    /// <param name="blobServiceUri">Blob のエンドポイント（https）。</param>
    /// <param name="credential">資格情報（本番はマネージド ID）。</param>
    public static IServiceCollection AddVerdyForecastBlobStorage(this IServiceCollection services, Uri blobServiceUri, TokenCredential credential)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(blobServiceUri);
        ArgumentNullException.ThrowIfNull(credential);
        if (blobServiceUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("Blob のエンドポイントは https にしてください。", nameof(blobServiceUri));
        }

        return services.AddVerdyForecastBlobStorage(new BlobServiceClient(blobServiceUri, credential));
    }

    /// <summary>
    /// Blob Storage のポートの実装を、作ったクライアントで登録する（結合テストが Azurite のクライアントを渡すため。本番は資格情報を受け取るほうを使う）。
    /// </summary>
    internal static IServiceCollection AddVerdyForecastBlobStorage(this IServiceCollection services, BlobServiceClient client)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(client);
        var rawContainer = client.GetBlobContainerClient(BlobRawDataStore.ContainerName);
        services.AddScoped<IRawDataStore>(provider =>
            new BlobRawDataStore(rawContainer, provider.GetRequiredService<IDbContextFactory<VerdyForecastDbContext>>()));
        var snapshotContainer = client.GetBlobContainerClient(BlobSnapshotStore.ContainerName);
        services.AddScoped<ISnapshotStore>(provider =>
            new BlobSnapshotStore(snapshotContainer, provider.GetRequiredService<IDbContextFactory<VerdyForecastDbContext>>()));
        return services;
    }
}
