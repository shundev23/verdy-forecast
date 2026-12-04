using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>Teams（Domain の Team をそのまま保存する）。</summary>
internal sealed class TeamConfiguration : IEntityTypeConfiguration<Team>
{
    public void Configure(EntityTypeBuilder<Team> builder)
    {
        builder.ToTable("Teams");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).UseHiLo(Sequences.TeamIds);
        builder.Property(t => t.Name).IsRequired();
    }
}

/// <summary>TeamExternalIds（取得元と値の組が主キー。チームを消さないので、カスケードしない）。</summary>
internal sealed class TeamExternalIdConfiguration : IEntityTypeConfiguration<TeamExternalIdRow>
{
    public void Configure(EntityTypeBuilder<TeamExternalIdRow> builder)
    {
        builder.ToTable("TeamExternalIds");
        builder.HasKey(r => new { r.Source, r.Value });
        builder.Property(r => r.Source).HasMaxLength(ExternalIdColumns.SourceMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Value).HasMaxLength(ExternalIdColumns.ValueMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.HasOne<Team>().WithMany().HasForeignKey(r => r.TeamId).OnDelete(DeleteBehavior.Restrict);
    }
}
