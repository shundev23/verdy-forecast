using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// Tags（Domain の Tag をそのまま保存する）。タグは消さない（使用中でなくする）。D9 の最初のリストは、マイグレーションで ID 1〜16 を表の順に入れる
/// （HasData は使わない。あとでモデルを変えたときに、画面 S6 で直したキーワードを上書きすることがあるため。作業指示書 3-2e の 4-1 への申し送り）。
/// </summary>
internal sealed class TagConfiguration : IEntityTypeConfiguration<Tag>
{
    /// <summary>種類の列の長さ。</summary>
    public const int KindMaxLength = 10;

    public void Configure(EntityTypeBuilder<Tag> builder)
    {
        builder.ToTable("Tags", table => table.HasCheckConstraint("CK_Tags_Kind", CheckConstraints.DefinedNames<TagKind>("Kind")));

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).UseHiLo(Sequences.TagIds);

        // 一意の索引で、文字をそのまま比べるため BIN2 にする（アプリの決まり（全角と半角、大文字と小文字の違いを無視する）より厳しくならない）
        builder.Property(t => t.Name).IsRequired().UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(t => t.Kind).HasConversion<string>().HasMaxLength(KindMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(t => t.Keywords).IsRequired();
        builder.Property(t => t.IsActive);

        // 同じ種類の中で、名前が重ならない（使用中でないタグも含む。作業指示書 3-2e の 4-1 への申し送り）。
        // アプリでも確かめている（TagNameRule）ので、違反は同時に保存したときにだけ起きる。そのときは tag.nameTaken の 409 にする
        builder.HasIndex(t => new { t.Kind, t.Name })
            .IsUnique()
            .HasDatabaseName(ConflictConstraints.TagsKindName);
    }
}
