using Microsoft.EntityFrameworkCore;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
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

    public DbSet<Player> Players => Set<Player>();

    public DbSet<Tag> Tags => Set<Tag>();

    public DbSet<MyPrediction> MyPredictions => Set<MyPrediction>();

    /// <summary>試合後のレビュー（子の表の出場の記録、採点、MVP、タグ、スタッツは、レビューから辿る）。</summary>
    public DbSet<MatchReview> MatchReviews => Set<MatchReview>();

    public DbSet<AuditLogRow> AuditLogs => Set<AuditLogRow>();

    /// <summary>モデルのバージョン（アプリは書かない。4-7 で手で INSERT する）。</summary>
    public DbSet<ModelVersionRow> ModelVersions => Set<ModelVersionRow>();

    public DbSet<ForecastRow> Forecasts => Set<ForecastRow>();

    public DbSet<TeamRatingRow> TeamRatings => Set<TeamRatingRow>();

    public DbSet<EvaluationRow> Evaluations => Set<EvaluationRow>();

    public DbSet<ProcessedMessageRow> ProcessedMessages => Set<ProcessedMessageRow>();

    /// <summary>取得データの原本の記録（原本は Blob。工場で作る別の DbContext で、すぐに保存する）。</summary>
    public DbSet<RawDataRecordRow> RawDataRecords => Set<RawDataRecordRow>();

    /// <summary>学習用のスナップショットのファイルの記録（ファイルは Blob。工場で作る別の DbContext で、すぐに保存する）。</summary>
    public DbSet<SnapshotRecordRow> SnapshotRecords => Set<SnapshotRecordRow>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<TeamId>().HaveConversion<TeamIdConverter>();
        configurationBuilder.Properties<MatchId>().HaveConversion<MatchIdConverter>();
        configurationBuilder.Properties<PlayerId>().HaveConversion<PlayerIdConverter>();
        configurationBuilder.Properties<TagId>().HaveConversion<TagIdConverter>();
        configurationBuilder.Properties<ShirtNumber>().HaveConversion<ShirtNumberConverter>();
        configurationBuilder.Properties<RatingScore>()
            .HaveConversion<RatingScoreConverter>()
            .HavePrecision(RatingScoreConverter.Precision, RatingScoreConverter.Scale);
        configurationBuilder.Properties<TagKeywords>()
            .HaveConversion<TagKeywordsConverter, TagKeywordsComparer>()
            .HaveMaxLength(TagKeywordsConverter.MaxLength);
        configurationBuilder.Properties<Name>().HaveConversion<NameConverter>().HaveMaxLength(Name.MaxLength);

        // シーズンの列は BIN2（手で流す SQL で、別の表のシーズンの列と比べられるように。照合順序の違う列どうしは比べられない。
        // 評価手順書 9.4 の、予想の Elo を始めたシーズンと試合のシーズン。作業指示書の「4-1c で決めたこと」）
        configurationBuilder.Properties<Season>()
            .HaveConversion<SeasonConverter>()
            .HaveMaxLength(SeasonConverter.MaxLength)
            .UseCollation(SqlServerSetup.BinaryCollation);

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
