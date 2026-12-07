using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// Evaluations（試合ごとの答え合わせの結果。試合と対象の組が主キー）。答え合わせし直すたびに、その試合の行を置き換える。
/// 対象は名前で保存し、定義された名前だけを許す（4-1 の方針の列挙と同じ）。予想スコアの一致と、使った予想は、そろうか全部空かの CHECK を付ける
/// （読み戻しで、片方だけの行を作らないため）。使った予想がモデルの行だけにあることは Domain の決まりで、CHECK にしない。
/// </summary>
internal sealed class EvaluationConfiguration : IEntityTypeConfiguration<EvaluationRow>
{
    /// <summary>対象の列の長さ（いちばん長い名前は MyPredictionBeforeReveal の24文字）。</summary>
    public const int SubjectMaxLength = 30;

    public void Configure(EntityTypeBuilder<EvaluationRow> builder)
    {
        builder.ToTable("Evaluations", table =>
        {
            table.HasCheckConstraint("CK_Evaluations_Subject", CheckConstraints.DefinedNames<EvaluationSubject>("Subject"));
            table.HasCheckConstraint("CK_Evaluations_Score", CheckConstraints.AllOrNone("ExactScore", "GoalDifference"));
            table.HasCheckConstraint(
                "CK_Evaluations_Forecast",
                CheckConstraints.AllOrNone("ModelVersionName", "ForecastCreatedAt", "ForecastDataAsOf"));
        });

        builder.HasKey(r => new { r.MatchId, r.Subject });
        builder.Property(r => r.Subject).HasConversion<string>().HasMaxLength(SubjectMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Rps);
        builder.Property(r => r.Brier);
        builder.Property(r => r.LogLoss);
        builder.Property(r => r.Hit);
        builder.Property(r => r.ExactScore);
        builder.Property(r => r.GoalDifference);

        // 外部キーの列は、参照先の主キーと同じ照合順序にする（違うと、外部キーを作れない）
        builder.Property(r => r.ModelVersionName).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.ForecastCreatedAt);
        builder.Property(r => r.ForecastDataAsOf);

        // 試合とバージョンは消さないので、カスケードしない
        builder.HasOne<Match>().WithMany().HasForeignKey(r => r.MatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ModelVersionRow>().WithMany().HasForeignKey(r => r.ModelVersionName).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
    }
}
