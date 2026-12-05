using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// MyPredictions（Domain の MyPrediction をそのまま保存する）。1試合に1つで、試合の ID が主キー。予想スコアと％は複合型の列に持ち、
/// モデルの予想を見せたときの写しは Snapshot で始まる列に持つ。同時の書き込みは rowversion で見つけて 409 にする（脅威モデルの T11。
/// 見る操作と消す操作が同時に来ても、見たあとの予想が消えない）。
/// </summary>
internal sealed class MyPredictionConfiguration : IEntityTypeConfiguration<MyPrediction>
{
    /// <summary>3択の列の長さ。</summary>
    public const int ChoiceMaxLength = 10;

    /// <summary>評価に使う確率の出どころの列の長さ。</summary>
    public const int EvaluationSourceMaxLength = 30;

    /// <summary>同時の書き込みを見つける列（rowversion。Domain にはない影のプロパティ）。</summary>
    public const string RowVersion = "RowVersion";

    private const string ModelRevealedAt = "ModelRevealedAt";

    // 写しの列のうち、写しがあれば必ず値があるもの（写しの％は、入れていなければ NULL）
    private static readonly string[] _requiredSnapshotColumns =
    [
        "SnapshotChoice",
        .. ScoreColumns("SnapshotPredicted"),
        .. PercentagesColumns("SnapshotEvaluation"),
        "SnapshotEvaluationSource",
        "SnapshotUpdatedAt",
    ];

    public void Configure(EntityTypeBuilder<MyPrediction> builder)
    {
        builder.ToTable("MyPredictions", table =>
        {
            table.HasCheckConstraint("CK_MyPredictions_Choice", CheckConstraints.DefinedNames<TeamOutcome>("Choice"));
            table.HasCheckConstraint("CK_MyPredictions_EvaluationSource", CheckConstraints.DefinedNames<EvaluationPercentagesSource>("EvaluationSource"));
            table.HasCheckConstraint("CK_MyPredictions_SnapshotChoice", CheckConstraints.DefinedNames<TeamOutcome>("SnapshotChoice"));
            table.HasCheckConstraint(
                "CK_MyPredictions_SnapshotEvaluationSource",
                CheckConstraints.DefinedNames<EvaluationPercentagesSource>("SnapshotEvaluationSource"));

            // ％は、3つそろうか、どれもないか（自分が入れた％と、写しの中の％）
            table.HasCheckConstraint("CK_MyPredictions_Percentages", CheckConstraints.AllOrNone(PercentagesColumns("Percent")));
            table.HasCheckConstraint("CK_MyPredictions_SnapshotPercentages", CheckConstraints.AllOrNone(PercentagesColumns("SnapshotPercent")));

            // 写しは、見せた日時があるときだけ、必ずある（片方だけにしない。作業指示書 4-1）
            table.HasCheckConstraint(
                "CK_MyPredictions_Snapshot",
                $"({CheckConstraints.AllNull([ModelRevealedAt, .. _requiredSnapshotColumns, .. PercentagesColumns("SnapshotPercent")])}) " +
                $"OR ({CheckConstraints.NoneNull([ModelRevealedAt, .. _requiredSnapshotColumns])})");
        });

        builder.HasKey(p => p.MatchId).HasName(ConflictConstraints.MyPredictionsPrimaryKey);
        builder.Property(p => p.MatchId).ValueGeneratedNever();
        MapChoice(builder.Property(p => p.Choice));
        builder.ComplexProperty(p => p.PredictedScore, score => MapScore(score, "Predicted"));
        builder.ComplexProperty(p => p.Percentages, percentages =>
        {
            percentages.IsRequired(false);
            MapPercentages(percentages, "Percent");
        });
        builder.ComplexProperty(p => p.EvaluationPercentages, percentages => MapPercentages(percentages, "Evaluation"));
        MapEvaluationSource(builder.Property(p => p.EvaluationSource));
        builder.Property(p => p.EnteredAt);
        builder.Property(p => p.UpdatedAt);
        builder.Property(p => p.ModelRevealedAt).HasColumnName(ModelRevealedAt);
        builder.ComplexProperty(p => p.SnapshotAtModelReveal, snapshot =>
        {
            snapshot.IsRequired(false);
            MapChoice(snapshot.Property(s => s.Choice)).HasColumnName("SnapshotChoice");
            snapshot.ComplexProperty(s => s.PredictedScore, score => MapScore(score, "SnapshotPredicted"));
            snapshot.ComplexProperty(s => s.Percentages, percentages =>
            {
                percentages.IsRequired(false);
                MapPercentages(percentages, "SnapshotPercent");
            });
            snapshot.ComplexProperty(s => s.EvaluationPercentages, percentages => MapPercentages(percentages, "SnapshotEvaluation"));
            MapEvaluationSource(snapshot.Property(s => s.EvaluationSource)).HasColumnName("SnapshotEvaluationSource");
            snapshot.Property(s => s.UpdatedAt).HasColumnName("SnapshotUpdatedAt");
        });

        // UPDATE と DELETE の WHERE に入り、読んだあとにほかの保存で変わっていれば、0行になって DbUpdateConcurrencyException（409）になる
        builder.Property<byte[]>(RowVersion).IsRowVersion().IsRequired();

        // 試合を消さないので、カスケードしない
        builder.HasOne<Match>().WithOne().HasForeignKey<MyPrediction>(p => p.MatchId).OnDelete(DeleteBehavior.Restrict);
    }

    private static PropertyBuilder<TeamOutcome> MapChoice(PropertyBuilder<TeamOutcome> choice) =>
        choice.HasConversion<string>().HasMaxLength(ChoiceMaxLength).UseCollation(SqlServerSetup.BinaryCollation);

    private static ComplexTypePropertyBuilder<TeamOutcome> MapChoice(ComplexTypePropertyBuilder<TeamOutcome> choice) =>
        choice.HasConversion<string>().HasMaxLength(ChoiceMaxLength).UseCollation(SqlServerSetup.BinaryCollation);

    private static PropertyBuilder<EvaluationPercentagesSource> MapEvaluationSource(PropertyBuilder<EvaluationPercentagesSource> source) =>
        source.HasConversion<string>().HasMaxLength(EvaluationSourceMaxLength).UseCollation(SqlServerSetup.BinaryCollation);

    private static ComplexTypePropertyBuilder<EvaluationPercentagesSource> MapEvaluationSource(
        ComplexTypePropertyBuilder<EvaluationPercentagesSource> source) =>
        source.HasConversion<string>().HasMaxLength(EvaluationSourceMaxLength).UseCollation(SqlServerSetup.BinaryCollation);

    private static void MapScore(ComplexPropertyBuilder<TeamScore> score, string prefix)
    {
        score.Property(s => s.GoalsFor).HasColumnName(prefix + "GoalsFor");
        score.Property(s => s.GoalsAgainst).HasColumnName(prefix + "GoalsAgainst");
    }

    private static void MapPercentages(ComplexPropertyBuilder<OutcomePercentages> percentages, string prefix)
    {
        percentages.Property(p => p.Win).HasColumnName(prefix + "Win");
        percentages.Property(p => p.Draw).HasColumnName(prefix + "Draw");
        percentages.Property(p => p.Loss).HasColumnName(prefix + "Loss");
    }

    private static string[] ScoreColumns(string prefix) => [prefix + "GoalsFor", prefix + "GoalsAgainst"];

    private static string[] PercentagesColumns(string prefix) => [prefix + "Win", prefix + "Draw", prefix + "Loss"];
}
