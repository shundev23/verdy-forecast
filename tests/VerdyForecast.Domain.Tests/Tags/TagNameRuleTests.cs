using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Tags;

/// <summary>
/// 同じ種類の中で、使用中でないタグも含めて、タグの名前が重ならない決まり（作業指示書 3-2e）。
/// タグ: 1「前線からのプレス」（良い）、2「古いタグ」（良い、使用中でない）、3「交代策」（悪い）、4「ＣＫの守備」（良い。全角）。
/// </summary>
public class TagNameRuleTests
{
    [Theory]
    [InlineData("前線からのプレス", TagKind.Good, true)]
    [InlineData("古いタグ", TagKind.Good, true)]
    [InlineData("前線からのプレス", TagKind.Bad, false)]
    [InlineData("ckの守備", TagKind.Good, true)]
    [InlineData("新しいタグ", TagKind.Good, false)]
    public void IsNameTaken_Create_ComparesSameKindIncludingInactive(string name, TagKind kind, bool taken)
    {
        // 使用中でないタグの名前も使えない（昔のタグは、作り直さずに使用中に戻す）。種類が違えば同じ名前でもよい。
        // 全角と半角、大文字と小文字の違いは、同じ名前とみなす
        TagNameRule.IsNameTaken(Tags(), changing: null, Make.NameOf(name), kind).ShouldBe(taken);
    }

    [Theory]
    [InlineData(1, "古いタグ", true)]
    [InlineData(1, "ＣＫの守備", true)]
    [InlineData(3, "前線からのプレス", false)]
    [InlineData(4, "CKの守備", false)]
    [InlineData(1, "前からのプレス", false)]
    public void IsNameTaken_Rename_ComparesWithOtherTagsOfSameKind(int tagId, string name, bool taken)
    {
        // 名前を変えるタグ自身とは比べない（全角を半角に直すだけの変更など）。悪いタグの名前は、良いタグの名前と同じでもよい
        var tags = Tags();
        var changing = tags.Single(t => t.Id.Value == tagId);

        TagNameRule.IsNameTaken(tags, changing, Make.NameOf(name), changing.Kind).ShouldBe(taken);
    }

    [Fact]
    public void IsNameTaken_WidthOnlyRenameMatchingAnotherTag_IsTaken()
    {
        // 書き方だけの直しも、名前の変更。そろえると同じになるほかのタグがあれば止める（決まりを作る前の「CKの守備」が、別にあるとき）
        var tags = Tags();
        tags.Add(TagOf(5, "CKの守備", TagKind.Good));

        TagNameRule.IsNameTaken(tags, tags[3], Make.NameOf("CKの守備"), TagKind.Good).ShouldBeTrue();
    }

    [Fact]
    public void IsNameTaken_UndefinedKind_Throws() =>
        // 定義されていない種類は、プログラムの誤り（黙って「重ならない」と答えない）
        Should.Throw<ArgumentOutOfRangeException>(() => TagNameRule.IsNameTaken(Tags(), changing: null, Make.NameOf("新しいタグ"), (TagKind)99))
            .ParamName.ShouldBe("kind");

    [Fact]
    public void IsNameTaken_NameUnchanged_DoesNotBlockOtherChanges()
    {
        // 前から同じ名前の悪いタグが2つある（決まりを作る前のデータなど）。名前を変えない変更（キーワードの直しなど）は止めない
        var tags = Tags();
        tags.Add(TagOf(5, "交代策", TagKind.Bad));

        TagNameRule.IsNameTaken(tags, tags[2], Make.NameOf("交代策"), TagKind.Bad).ShouldBeFalse();
    }

    [Fact]
    public void IsNameTaken_NamesWithUnnormalizableCharacters_AreComparedWithoutThrowing()
    {
        // 比べるときに正規化するが、マスタや入力の名前に U+FFFE や対になっていないサロゲートがあっても落ちない
        // （画面 S6 の名前は断るが、Domain の Name は、そうした文字も受け取る）
        var tags = Tags();
        tags.Add(TagOf(5, "x" + (char)0xFFFE, TagKind.Good));

        TagNameRule.IsNameTaken(tags, changing: null, Make.NameOf("新しいタグ"), TagKind.Good).ShouldBeFalse();
        TagNameRule.IsNameTaken(tags, changing: null, Make.NameOf("y" + (char)0xD800), TagKind.Good).ShouldBeFalse();
    }

    private static List<Tag> Tags()
    {
        var oldTag = TagOf(2, "古いタグ", TagKind.Good);
        oldTag.Deactivate();
        return [TagOf(1, "前線からのプレス", TagKind.Good), oldTag, TagOf(3, "交代策", TagKind.Bad), TagOf(4, "ＣＫの守備", TagKind.Good)];
    }

    private static Tag TagOf(int id, string name, TagKind kind) => Tag.Create(Make.NameOf(name), kind, TagKeywords.None).WithId(id);
}
