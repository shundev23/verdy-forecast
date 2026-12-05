using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// AuditLogs（監査ログ。ID は DB が決める IDENTITY で、FetchLogs と同じ）。予想を消しても記録は残すので、試合への外部キーはカスケードしない。
/// コミットの途中で接続が切れて保存をやり直したとき、まれに同じ記録が2件になる（日時と項目は同じ。作業指示書の「4-1b の方針で決めたこと」で受け入れた）。
/// </summary>
internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLogRow>
{
    /// <summary>変更の対象の列の長さ。</summary>
    public const int TargetMaxLength = 20;

    /// <summary>変更の種類の列の長さ。</summary>
    public const int ActionMaxLength = 10;

    public void Configure(EntityTypeBuilder<AuditLogRow> builder)
    {
        builder.ToTable("AuditLogs", table =>
        {
            table.HasCheckConstraint("CK_AuditLogs_Target", CheckConstraints.DefinedNames<AuditTarget>("Target"));
            table.HasCheckConstraint("CK_AuditLogs_Action", CheckConstraints.DefinedNames<AuditAction>("Action"));
        });

        builder.HasKey(r => r.Id);
        builder.Property(r => r.OccurredAt);
        builder.Property(r => r.Target).HasConversion<string>().HasMaxLength(TargetMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Action).HasConversion<string>().HasMaxLength(ActionMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.HasOne<Match>().WithMany().HasForeignKey(r => r.MatchId).OnDelete(DeleteBehavior.Restrict);

        // 記録は消さないので、項目もカスケードしない
        builder.HasMany(r => r.Items).WithOne().HasForeignKey(item => item.AuditLogId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>AuditLogItems（1件の記録の、変わった項目。記録と項目の組が主キー）。</summary>
internal sealed class AuditLogItemConfiguration : IEntityTypeConfiguration<AuditLogItemRow>
{
    /// <summary>項目の列の長さ。</summary>
    public const int ItemMaxLength = 20;

    public void Configure(EntityTypeBuilder<AuditLogItemRow> builder)
    {
        builder.ToTable("AuditLogItems", table => table.HasCheckConstraint("CK_AuditLogItems_Item", CheckConstraints.DefinedNames<AuditItem>("Item")));
        builder.HasKey(item => new { item.AuditLogId, item.Item });
        builder.Property(item => item.Item).HasConversion<string>().HasMaxLength(ItemMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
    }
}
