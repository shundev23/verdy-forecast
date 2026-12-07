using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Infrastructure.Persistence;
using VerdyForecast.Infrastructure.Persistence.Repositories;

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
}
