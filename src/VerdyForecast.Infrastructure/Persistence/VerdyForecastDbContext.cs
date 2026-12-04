using Microsoft.EntityFrameworkCore;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.Persistence.Conversions;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// アプリの DB（作業指示書の7章）。変えるもの（チーム、試合など）は Domain の型をそのまま、変えない記録は行のクラスで持つ
/// （作業指示書の「4-1 の方針で決めたこと」）。DI のスコープごとに1つ使い、1つのスコープで呼ぶ書き込みのユースケースは1つだけにする
/// （保存しなかった変更は、この中に残り、次の保存で一緒に保存されるため）。
/// </summary>
internal sealed class VerdyForecastDbContext(DbContextOptions<VerdyForecastDbContext> options) : DbContext(options)
{
    public DbSet<Team> Teams => Set<Team>();

    public DbSet<TeamExternalIdRow> TeamExternalIds => Set<TeamExternalIdRow>();

    public DbSet<Match> Matches => Set<Match>();

    public DbSet<MatchExternalIdRow> MatchExternalIds => Set<MatchExternalIdRow>();

    public DbSet<FetchLogRow> FetchLogs => Set<FetchLogRow>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<TeamId>().HaveConversion<TeamIdConverter>();
        configurationBuilder.Properties<MatchId>().HaveConversion<MatchIdConverter>();
        configurationBuilder.Properties<Name>().HaveConversion<NameConverter>().HaveMaxLength(Name.MaxLength);
        configurationBuilder.Properties<Season>().HaveConversion<SeasonConverter>().HaveMaxLength(SeasonConverter.MaxLength);
        configurationBuilder.Properties<KickoffTime>().HaveConversion<KickoffTimeConverter>().HavePrecision(DateTimePrecision);

        // 時刻は datetimeoffset(7)（UTC のまま。.NET の 100ns の細かさで同じ値に戻る）
        configurationBuilder.Properties<DateTimeOffset>().HavePrecision(DateTimePrecision);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        Sequences.Configure(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(VerdyForecastDbContext).Assembly);
    }

    private const int DateTimePrecision = 7;
}
