using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// MatchReviews（Domain の MatchReview をそのまま保存する）。1試合に1つで、試合の ID が主キー。出場の記録、採点、MVP、戦術タグ、スタッツは
/// 子の表に持つ（作業指示書の「4-1b の方針で決めたこと」の「レビューの子の表」）。rowversion は付けない（同じレビューを2つの画面で同時に
/// 保存したことは見つけない。どちらも相手の保存の前に読んだとき、同じ行の同じ列の変更は後の保存が勝ち、ほかの変更（別の行と、同じ行の
/// 別の列）は混ざる。ぶつかって起きる制約の違反だけを 409 にする。同じく④）。
/// </summary>
internal sealed class MatchReviewConfiguration : IEntityTypeConfiguration<MatchReview>
{
    /// <summary>子の表の、試合の列（Domain にはない影のプロパティ。子の表のキーの一部で、レビューへの外部キー）。</summary>
    public const string MatchId = "MatchId";

    public void Configure(EntityTypeBuilder<MatchReview> builder)
    {
        builder.ToTable("MatchReviews");

        builder.HasKey(r => r.MatchId).HasName(ConflictConstraints.MatchReviewsPrimaryKey);
        builder.Property(r => r.MatchId).ValueGeneratedNever();

        // 2,000文字（UTF-16 の単位。nvarchar と同じ数え方）。本文は私的な内容なので、索引を付けない（脅威モデルの T26）
        builder.Property(r => r.Memo).HasMaxLength(ReviewMemo.MaxLength).IsRequired();

        // 子の表の行は、レビューから外れたら EF Core が消す（外部キーが主キーの一部なので、削除の動きの設定によらない。ClientCascade との違いは
        // レビュー自体を消すときだけ出るが、レビューは消さない。DB の外部キーはカスケードしない）。SaveMatchReview は、保存のたびに
        // 出場の記録などを新しいインスタンスに差し替える。同じキーの行は、消すと足すが1つの UPDATE（変わった列だけ）にまとまる
        builder.HasMany(r => r.Appearances).WithOne().HasForeignKey(MatchId).OnDelete(DeleteBehavior.ClientCascade);
        builder.HasMany(r => r.Ratings).WithOne().HasForeignKey(MatchId).OnDelete(DeleteBehavior.ClientCascade);
        builder.HasMany(r => r.Tags).WithOne().HasForeignKey(MatchId).OnDelete(DeleteBehavior.ClientCascade);
        builder.HasOne(r => r.Mvp).WithOne().HasForeignKey<MvpSelection>(MatchId).OnDelete(DeleteBehavior.ClientCascade);
        builder.HasOne(r => r.Stats).WithOne().HasForeignKey<MatchStats>(MatchId).OnDelete(DeleteBehavior.ClientCascade);

        // 試合を消さないので、カスケードしない
        builder.HasOne<Match>().WithOne().HasForeignKey<MatchReview>(r => r.MatchId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// PlayerAppearances（レビューの出場の記録。試合と選手の組が主キー）。選手は消さないので、選手への外部キーはカスケードしない
/// （作業指示書 3-2e の 4-1 への申し送り）。
/// </summary>
internal sealed class PlayerAppearanceConfiguration : IEntityTypeConfiguration<PlayerAppearance>
{
    public void Configure(EntityTypeBuilder<PlayerAppearance> builder)
    {
        builder.ToTable("PlayerAppearances");

        builder.Property<MatchId>(MatchReviewConfiguration.MatchId);
        builder.HasKey(MatchReviewConfiguration.MatchId, nameof(PlayerAppearance.PlayerId)).HasName(ConflictConstraints.PlayerAppearancesPrimaryKey);

        // 読み取り専用のプロパティは、決まりでは対応させないので、1つずつ書く（読み戻しでは、EF Core がコンストラクターの引数で入れる）
        builder.Property(a => a.PlayerId);
        builder.Property(a => a.Minutes);
        builder.Property(a => a.Goals);
        builder.Property(a => a.Assists);
        builder.Property(a => a.YellowCards);
        builder.Property(a => a.SentOff);
        builder.Property(a => a.OwnGoals);

        builder.HasOne<Player>().WithMany().HasForeignKey(a => a.PlayerId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// PlayerRatings（レビューの採点。試合と選手の組が主キー）。参考点と最終点は decimal(3,1) で、ないときは NULL。採点の選手は、出場の記録にいる
/// 選手だけ（出場の記録への外部キー）。この外部キーは ClientNoAction（EF Core は、出場の記録を消しても採点に何もせず、DB の制約に任せる。
/// Restrict にすると、出場の記録を差し替える保存し直しが、EF Core の「関係が切れた」という例外で失敗する）。
/// </summary>
internal sealed class PlayerRatingConfiguration : IEntityTypeConfiguration<PlayerRating>
{
    public void Configure(EntityTypeBuilder<PlayerRating> builder)
    {
        builder.ToTable("PlayerRatings");

        builder.Property<MatchId>(MatchReviewConfiguration.MatchId);
        builder.HasKey(MatchReviewConfiguration.MatchId, nameof(PlayerRating.PlayerId)).HasName(ConflictConstraints.PlayerRatingsPrimaryKey);
        builder.Property(r => r.PlayerId);
        builder.Property(r => r.Reference);
        builder.Property(r => r.Final);

        // 同時の保存で、片方が出場の記録を消し、もう片方が採点を足すと、この外部キーの違反になり、409 にする（名前で選ぶ。ConflictConstraints）
        builder.HasOne<PlayerAppearance>()
            .WithMany()
            .HasForeignKey(MatchReviewConfiguration.MatchId, nameof(PlayerRating.PlayerId))
            .OnDelete(DeleteBehavior.ClientNoAction)
            .HasConstraintName(ConflictConstraints.PlayerRatingsAppearance);
    }
}

/// <summary>
/// MatchMvps（レビューの MVP。試合と選手の組が主キー）。1試合に1人は、MatchReviews との1対1で付く一意の索引で守る。MVP の選手は、出場の記録に
/// いる選手だけ（出場の記録への外部キー。ClientNoAction の理由は採点と同じ）。主キーを試合だけにしないのは、「MVP の選手の出場の記録を消し、
/// 別の選手を MVP にする」保存が、外部キーの違反で失敗するため（作業指示書の「4-1b の方針で決めたこと」の②）。
/// </summary>
internal sealed class MvpSelectionConfiguration : IEntityTypeConfiguration<MvpSelection>
{
    public void Configure(EntityTypeBuilder<MvpSelection> builder)
    {
        builder.ToTable("MatchMvps");

        builder.Property<MatchId>(MatchReviewConfiguration.MatchId);
        builder.HasKey(MatchReviewConfiguration.MatchId, nameof(MvpSelection.PlayerId)).HasName(ConflictConstraints.MatchMvpsPrimaryKey);
        builder.Property(m => m.PlayerId);
        builder.Property(m => m.IsManual);

        // 1試合に1人（レビューとの1対1の外部キーに付く一意の索引）。MVP を別の選手に変える保存では、EF Core が、この索引を見て、
        // 前の行の DELETE を新しい行の INSERT より先に出す。同時の保存で、2つの要求が別の選手を MVP にすると、この索引の違反になり、409 にする
        builder.HasIndex(MatchReviewConfiguration.MatchId).IsUnique().HasDatabaseName(ConflictConstraints.MatchMvpsMatch);

        builder.HasOne<PlayerAppearance>()
            .WithMany()
            .HasForeignKey(MatchReviewConfiguration.MatchId, nameof(MvpSelection.PlayerId))
            .OnDelete(DeleteBehavior.ClientNoAction)
            .HasConstraintName(ConflictConstraints.MatchMvpsAppearance);
    }
}

/// <summary>ReviewTags（レビューに付けた戦術タグ。試合とタグの組が主キー）。タグは消さないので、タグへの外部キーはカスケードしない。</summary>
internal sealed class ReviewTagConfiguration : IEntityTypeConfiguration<ReviewTag>
{
    /// <summary>選び方の列の長さ。</summary>
    public const int SourceMaxLength = 10;

    public void Configure(EntityTypeBuilder<ReviewTag> builder)
    {
        builder.ToTable("ReviewTags", table => table.HasCheckConstraint("CK_ReviewTags_Source", CheckConstraints.DefinedNames<TagSource>("Source")));

        builder.Property<MatchId>(MatchReviewConfiguration.MatchId);
        builder.HasKey(MatchReviewConfiguration.MatchId, nameof(ReviewTag.TagId)).HasName(ConflictConstraints.ReviewTagsPrimaryKey);
        builder.Property(t => t.TagId);
        builder.Property(t => t.Source).HasConversion<string>().HasMaxLength(SourceMaxLength).UseCollation(SqlServerSetup.BinaryCollation);

        builder.HasOne<Tag>().WithMany().HasForeignKey(t => t.TagId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// MatchStats（レビューのスタッツ。試合が主キー）。スタッツを入れていないレビューには、行がない（Domain が、どの項目も空のスタッツを null にする）。
/// ヴェルディと相手の値は、複合型の列（Verdy と Opponent で始まる列。入れていない項目は NULL）。どの項目も NULL の側は、
/// TeamMatchStats.Empty と同じ値に読み戻る。走行距離は decimal(6,3)（200km まで、0.001km 刻み。作業指示書 3-3）。
/// </summary>
internal sealed class MatchStatsConfiguration : IEntityTypeConfiguration<MatchStats>
{
    /// <summary>走行距離の列の桁数（200.000 の6桁）。</summary>
    public const int DistancePrecision = 6;

    /// <summary>走行距離の列の小数の桁数（TeamMatchStats の刻みの 0.001km）。</summary>
    public const int DistanceScale = 3;

    public void Configure(EntityTypeBuilder<MatchStats> builder)
    {
        builder.ToTable("MatchStats");

        builder.Property<MatchId>(MatchReviewConfiguration.MatchId);
        builder.HasKey(MatchReviewConfiguration.MatchId).HasName(ConflictConstraints.MatchStatsPrimaryKey);
        builder.ComplexProperty(s => s.Verdy, team => MapTeam(team, "Verdy"));
        builder.ComplexProperty(s => s.Opponent, team => MapTeam(team, "Opponent"));
    }

    private static void MapTeam(ComplexPropertyBuilder<TeamMatchStats> team, string prefix)
    {
        team.Property(t => t.PossessionPercent).HasColumnName(prefix + "PossessionPercent");
        team.Property(t => t.Shots).HasColumnName(prefix + "Shots");
        team.Property(t => t.ShotsOnTarget).HasColumnName(prefix + "ShotsOnTarget");
        team.Property(t => t.CornerKicks).HasColumnName(prefix + "CornerKicks");
        team.Property(t => t.DistanceKm).HasColumnName(prefix + "DistanceKm").HasPrecision(DistancePrecision, DistanceScale);
        team.Property(t => t.Sprints).HasColumnName(prefix + "Sprints");
    }
}
