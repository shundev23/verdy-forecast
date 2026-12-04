using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>Matches（Domain の Match をそのまま保存する）。</summary>
internal sealed class MatchConfiguration : IEntityTypeConfiguration<Match>
{
    /// <summary>状態の列の長さ。</summary>
    public const int StatusMaxLength = 20;

    public void Configure(EntityTypeBuilder<Match> builder)
    {
        builder.ToTable("Matches", table =>
        {
            // ホームとアウェイが同じチームの試合は、Domain が作らない（Match.Schedule）。手で流す SQL でも入らないようにする
            // （EloReplay のシーズンを始められなかったときの処理を、届かないままにするため。Phase 3 の完了確認の 4-1 への申し送り）
            table.HasCheckConstraint("CK_Matches_DifferentTeams", "[HomeTeamId] <> [AwayTeamId]");

            // 90分のスコアは、両チームそろっているか、どちらもないか
            table.HasCheckConstraint(
                "CK_Matches_Score",
                "([HomeGoals] IS NULL AND [AwayGoals] IS NULL) OR ([HomeGoals] IS NOT NULL AND [AwayGoals] IS NOT NULL)");

            // 状態は、定義された名前だけ（EF Core の標準の変換は、空の文字列や数字の文字列も列挙の値として読んでしまうため）。
            // 列の照合順序が BIN2 なので、大文字と小文字の違う名前も入らない
            table.HasCheckConstraint("CK_Matches_Status", StatusNamesConstraint());
        });

        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).UseHiLo(Sequences.MatchIds);
        builder.Property(m => m.Season).IsRequired().UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(m => m.Kickoff).IsRequired();
        builder.Property(m => m.Status).HasConversion<string>().HasMaxLength(StatusMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(m => m.WasSuspended);

        // 90分のスコア（null なら、まだ終わっていない）。Score の Home と Away は、HomeGoals と AwayGoals の2列
        builder.ComplexProperty(m => m.Score, score =>
        {
            score.IsRequired(false);
            score.Property(s => s.Home).HasColumnName("HomeGoals");
            score.Property(s => s.Away).HasColumnName("AwayGoals");
        });

        // チームを消さないので、カスケードしない
        builder.HasOne<Team>().WithMany().HasForeignKey(m => m.HomeTeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Team>().WithMany().HasForeignKey(m => m.AwayTeamId).OnDelete(DeleteBehavior.Restrict);
    }

    // [Status] IN (N'Scheduled', N'Postponed', N'Finished')。列挙に値を足したら、モデルの差分として新しいマイグレーションに出る
    internal static string StatusNamesConstraint() =>
        "[Status] IN (" + string.Join(", ", Enum.GetNames<MatchStatus>().Select(name => "N'" + name + "'")) + ")";
}

/// <summary>MatchExternalIds（取得元と値の組が主キー。試合を消さないので、カスケードしない）。</summary>
internal sealed class MatchExternalIdConfiguration : IEntityTypeConfiguration<MatchExternalIdRow>
{
    public void Configure(EntityTypeBuilder<MatchExternalIdRow> builder)
    {
        builder.ToTable("MatchExternalIds");
        builder.HasKey(r => new { r.Source, r.Value });
        builder.Property(r => r.Source).HasMaxLength(ExternalIdColumns.SourceMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Value).HasMaxLength(ExternalIdColumns.ValueMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.HasOne<Match>().WithMany().HasForeignKey(r => r.MatchId).OnDelete(DeleteBehavior.Restrict);
    }
}
