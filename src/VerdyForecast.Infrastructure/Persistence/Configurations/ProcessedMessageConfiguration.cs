using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// ProcessedMessages（処理済みのメッセージ。メッセージの ID が主キー）。同じメッセージを2つの処理が同時に処理すると、あとの保存が主キーの違反に
/// なり、処理の書き込みごと巻き戻る（IProcessedMessageStore の約束）。この主キーの違反は 409 にする（処理の書き込みの行が先にぶつかると
/// 500。作業指示書の「4-1c で決めたこと」の④）。
/// </summary>
internal sealed class ProcessedMessageConfiguration : IEntityTypeConfiguration<ProcessedMessageRow>
{
    public void Configure(EntityTypeBuilder<ProcessedMessageRow> builder)
    {
        builder.ToTable("ProcessedMessages");
        builder.HasKey(r => r.MessageId).HasName(ConflictConstraints.ProcessedMessagesPrimaryKey);

        // ID はメッセージのもの。EF Core に作らせない（Guid の主キーは、既定では空の ID を別の ID に変えて保存し、二重処理を見逃すため）
        builder.Property(r => r.MessageId).ValueGeneratedNever();
        builder.Property(r => r.ProcessedAt);
    }
}
