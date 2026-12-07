using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// TeamRatings（試合ごとのレーティングの変化。モデルのバージョンと試合の組が主キー）。計算し直すたびに、そのバージョンの行を置き換える
/// （同じキーの「消して足す」は、EF Core が変わった列だけの UPDATE にまとめ、同じ値なら何も送らない）。値の CHECK は付けない（書き込みは Domain を通る）。
/// </summary>
internal sealed class TeamRatingConfiguration : IEntityTypeConfiguration<TeamRatingRow>
{
    public void Configure(EntityTypeBuilder<TeamRatingRow> builder)
    {
        builder.ToTable("TeamRatings");
        builder.HasKey(r => new { r.ModelVersionName, r.MatchId });

        // 外部キーの列は、参照先の主キーと同じ照合順序にする（違うと、外部キーを作れない）
        builder.Property(r => r.ModelVersionName).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Kickoff);
        builder.Property(r => r.HomeBefore);
        builder.Property(r => r.HomeAfter);
        builder.Property(r => r.AwayBefore);
        builder.Property(r => r.AwayAfter);

        // バージョン、試合、チームは消さないので、カスケードしない
        builder.HasOne<ModelVersionRow>().WithMany().HasForeignKey(r => r.ModelVersionName).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Match>().WithMany().HasForeignKey(r => r.MatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Team>().WithMany().HasForeignKey(r => r.HomeTeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Team>().WithMany().HasForeignKey(r => r.AwayTeamId).OnDelete(DeleteBehavior.Restrict);
    }
}
