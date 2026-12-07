using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// RawDataRecords（作業指示書 4-2a）。書くのはアプリの <see cref="Storage.BlobRawDataStore"/> だけで、そこで値を確かめるので、値の CHECK は付けない
/// （「4-1 の方針で決めたこと」）。場所は一意で、Blob の名前と同じく、大文字と小文字を区別する（BIN2）。
/// </summary>
internal sealed class RawDataRecordConfiguration : IEntityTypeConfiguration<RawDataRecordRow>
{
    /// <summary>場所の列の長さ（"raw/" 4 + 取得元 50 + "/yyyy/MM/dd/" 12 + 取得の ID 100 + ".json" 5 = 171 に、余裕を持たせる）。</summary>
    public const int LocationMaxLength = 200;

    /// <summary>SHA-256 の列の長さ（16進数で64文字）。</summary>
    public const int Sha256Length = 64;

    /// <summary>中身の形式の列の長さ。</summary>
    public const int ContentTypeMaxLength = 100;

    public void Configure(EntityTypeBuilder<RawDataRecordRow> builder)
    {
        builder.ToTable("RawDataRecords");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Source).HasMaxLength(ExternalIdColumns.SourceMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Location).HasMaxLength(LocationMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Sha256).HasMaxLength(Sha256Length).IsFixedLength().IsUnicode(false).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.Length);
        builder.Property(r => r.ContentType).HasMaxLength(ContentTypeMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.FetchedAt);
        builder.HasIndex(r => r.Location).IsUnique();
        builder.HasIndex(r => new { r.Source, r.FetchedAt });
    }
}
