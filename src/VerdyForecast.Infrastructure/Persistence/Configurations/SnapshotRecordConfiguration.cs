using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// SnapshotRecords（作業指示書 4-2b）。書くのはアプリの <see cref="Storage.BlobSnapshotStore"/> だけで、そこで値を作るので、値の CHECK は付けない
/// （「4-1 の方針で決めたこと」）。場所は一意で、Blob の名前と同じく、大文字と小文字を区別する（BIN2）。書き出しの名前で探せるように索引を付ける。
/// </summary>
internal sealed class SnapshotRecordConfiguration : IEntityTypeConfiguration<SnapshotRecordRow>
{
    /// <summary>書き出しの名前の列の長さ（yyyyMMddTHHmmssfffZ の 19 文字に、余裕を持たせる）。</summary>
    public const int NameMaxLength = 30;

    /// <summary>場所の列の長さ（"snapshots/" 10 + 名前 19 + "/" 1 + いちばん長い表の名前 25 + ".csv" 4 = 59 に、余裕を持たせる）。</summary>
    public const int LocationMaxLength = 100;

    public void Configure(EntityTypeBuilder<SnapshotRecordRow> builder)
    {
        builder.ToTable("SnapshotRecords");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Name).HasMaxLength(NameMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Location).HasMaxLength(LocationMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Sha256)
            .HasMaxLength(RawDataRecordConfiguration.Sha256Length)
            .IsFixedLength()
            .IsUnicode(false)
            .UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Length);
        builder.Property(r => r.Rows);
        builder.Property(r => r.CreatedAt);
        builder.HasIndex(r => r.Location).IsUnique();
        builder.HasIndex(r => r.Name);
    }
}
