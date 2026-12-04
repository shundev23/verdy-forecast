using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>FetchLogs（取得元ごとに、試した日時のいちばん新しい記録を探す。作業指示書 3-2c-2 の 4-1 への申し送り）。</summary>
internal sealed class FetchLogConfiguration : IEntityTypeConfiguration<FetchLogRow>
{
    /// <summary>エラーの Code の列の長さ。</summary>
    public const int ErrorCodeMaxLength = 100;

    public void Configure(EntityTypeBuilder<FetchLogRow> builder)
    {
        builder.ToTable("FetchLogs");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Source).HasMaxLength(ExternalIdColumns.SourceMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.AttemptedAt);
        builder.Property(r => r.ErrorCode).HasMaxLength(ErrorCodeMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.HasIndex(r => new { r.Source, r.AttemptedAt });
    }
}
