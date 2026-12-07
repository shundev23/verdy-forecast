using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// ModelVersions（作業指示書の「4-1c で決めたこと」の③と⑤）。アプリは書かず、自分が 4-7 で手で INSERT するので、Domain を通らない。
/// そのため、Domain が受け付ける範囲（EloSettings.Create）と UTC の CHECK を付ける（読み戻しは Domain の作り方を通し、範囲の外の行があると
/// 例外になって、予想を作る処理がすべて止まるため）。名前の CHECK は、Domain の Name より厳しい、DB だけの決まり（英数字と - . _ だけ。
/// 名前は手で打ち、締め切りが同じバージョンは名前の序数の順で後のものを使うので、全角の文字などで並びが変わらないように）。
/// 行を変えず、消さない決まり（作業指示書の7章）は、トリガーで守る（ポータルでつなぐ自分は dbo なので、DENY では止まらない）。
/// </summary>
internal sealed class ModelVersionConfiguration : IEntityTypeConfiguration<ModelVersionRow>
{
    /// <summary>
    /// UPDATE と DELETE を断るトリガー（マイグレーションで作る）。EF Core はこの表に書かないが、もし書くときに、トリガーのある表で使えない
    /// OUTPUT 句を使わないように、モデルにも書いておく。
    /// </summary>
    public const string NoChangeTrigger = "TR_ModelVersions_NoUpdateOrDelete";

    /// <summary>
    /// 名前の CHECK。空でなく、英数字と - . _ だけ。LIKE の文字の範囲は、列の照合順序（BIN2）で、コードポイントの順に比べる。
    /// - は範囲の記号と取られないように先頭に置く（末尾に置くと、- と _ を含む名前を断った。本物の SQL Server で確かめた）。
    /// LIKE は = と違って末尾の空白も比べるので、前後の空白も断る。空の文字列は LIKE では断れないので、DATALENGTH で断る。
    /// </summary>
    public const string NameRule = "DATALENGTH([Name]) > 0 AND [Name] NOT LIKE N'%[^-0-9A-Za-z._]%'";

    public void Configure(EntityTypeBuilder<ModelVersionRow> builder)
    {
        builder.ToTable("ModelVersions", table =>
        {
            table.HasCheckConstraint("CK_ModelVersions_Name", NameRule);

            // EloSettings.Create と同じ範囲（float の列は NaN と無限大を持てないので、範囲だけでよい。係数は有限ならどれでもよいので付けない）
            table.HasCheckConstraint("CK_ModelVersions_EloK", "[EloK] > 0 AND [EloK] <= 100");
            table.HasCheckConstraint("CK_ModelVersions_EloHomeAdvantage", "[EloHomeAdvantage] >= 0 AND [EloHomeAdvantage] <= 400");
            table.HasCheckConstraint("CK_ModelVersions_EloCarryOver", "[EloCarryOver] >= 0 AND [EloCarryOver] <= 1");

            // 締め切りは UTC（+00:00）。時差を書かない日時の文字列は、UTC として入る
            table.HasCheckConstraint("CK_ModelVersions_CoefficientsDataCutoff", "DATEPART(TZOFFSET, [CoefficientsDataCutoff]) = 0");

            table.HasTrigger(NoChangeTrigger);
        });

        builder.HasKey(r => r.Name);
        builder.Property(r => r.Name).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(r => r.EloK);
        builder.Property(r => r.EloHomeAdvantage);
        builder.Property(r => r.EloCarryOver);
        builder.Property(r => r.HomeIntercept);
        builder.Property(r => r.AwayIntercept);
        builder.Property(r => r.Slope);
        builder.Property(r => r.CoefficientsDataCutoff);
        builder.Property(r => r.BeatsBaselines);
    }
}
