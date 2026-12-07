using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// Forecasts（モデルの予想。足すだけ）。ID は HiLo（足したときに決まり、作った日時が同じ予想の並びの順になる）。試合ごとに読むので、
/// 試合と作った日時の索引を付ける。予想の中身の列には一意の索引を付けない（違反の文に値が入るため。脅威モデルの T11、T26）。
/// 値の CHECK も付けない（書き込みは Domain を通る。作業指示書の「4-1 の方針で決めたこと」）。
/// </summary>
internal sealed class ForecastConfiguration : IEntityTypeConfiguration<ForecastRow>
{
    public void Configure(EntityTypeBuilder<ForecastRow> builder)
    {
        builder.ToTable("Forecasts");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).UseHiLo(Sequences.ForecastIds);

        // 外部キーの列は、参照先の主キーと同じ照合順序にする（違うと、外部キーを作れない）
        builder.Property(r => r.ModelVersionName).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.CreatedAt);
        builder.Property(r => r.DataAsOf);
        builder.Property(r => r.HomeRatingBefore);
        builder.Property(r => r.AwayRatingBefore);
        builder.Property(r => r.HomeExpectedGoals);
        builder.Property(r => r.AwayExpectedGoals);
        builder.Property(r => r.HomeWinProbability);
        builder.Property(r => r.DrawProbability);
        builder.Property(r => r.AwayWinProbability);

        // 確率の121個の JSON の配列（EF Core のプリミティブのコレクション。ポータルでは OPENJSON で読める）。列の型は nvarchar(max) と書いておく
        // （json 型の列は、テストの SQL Server 2022 のコンテナで作れない。作業指示書の「4-1 の方針で決めたこと」の接続）。長さの上限は付けない
        // （上限を超えたときの切り捨てのエラー 2628 は、値を文に入れるため。T26）
        builder.PrimitiveCollection(r => r.ScoreDistribution).HasColumnType("nvarchar(max)");

        // シーズンの列は、規約で BIN2（Matches.Season と比べられるように。評価手順書 9.4）
        builder.Property(r => r.EloStartSeason);

        builder.HasIndex(r => new { r.MatchId, r.CreatedAt });

        // 試合とバージョンは消さないので、カスケードしない
        builder.HasOne<Match>().WithMany().HasForeignKey(r => r.MatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ModelVersionRow>().WithMany().HasForeignKey(r => r.ModelVersionName).OnDelete(DeleteBehavior.Restrict);
    }
}
