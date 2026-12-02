using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Tags;

public class TagTests
{
    [Fact]
    public void Create_IsActiveWithGivenValues()
    {
        var tag = Tag.Create(Make.NameOf("前線からのプレス"), TagKind.Good, KeywordsOf("プレス", "ハイプレス"));

        tag.Name.ShouldBe(Make.NameOf("前線からのプレス"));
        tag.Kind.ShouldBe(TagKind.Good);
        tag.Keywords.Values.ShouldBe(["プレス", "ハイプレス"]);
        tag.IsActive.ShouldBeTrue();
    }

    [Fact]
    public void Rename_ChangesName()
    {
        var tag = Tag.Create(Make.NameOf("前線からの守備"), TagKind.Good, TagKeywords.None);

        tag.Rename(Make.NameOf("ハイプレス"));

        tag.Name.ShouldBe(Make.NameOf("ハイプレス"));
    }

    [Fact]
    public void ChangeKeywords_ReplacesKeywords()
    {
        var tag = Tag.Create(Make.NameOf("前線からのプレス"), TagKind.Good, KeywordsOf("プレス"));

        tag.ChangeKeywords(KeywordsOf("前から"));

        tag.Keywords.Values.ShouldBe(["前から"]);
    }

    [Fact]
    public void DeactivateAndActivate_ChangeIsActive()
    {
        var tag = Tag.Create(Make.NameOf("セットプレーの失点"), TagKind.Bad, TagKeywords.None);

        tag.Deactivate();
        tag.IsActive.ShouldBeFalse();

        tag.Activate();
        tag.IsActive.ShouldBeTrue();
    }

    [Fact]
    public void Create_UndefinedKind_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => Tag.Create(Make.NameOf("タグ"), (TagKind)99, TagKeywords.None)).ParamName.ShouldBe("kind");

    // ---- AI が出した語句から、候補にするか（作業指示書 D9） ----

    [Theory]
    [InlineData("前線からのプレス")]
    [InlineData("後半の前線からのプレスが効いた")]
    public void IsSuggestedBy_PhraseContainsName_IsTrue(string phrase) =>
        PressingTag().IsSuggestedBy(phrase).ShouldBeTrue();

    [Theory]
    [InlineData("ハイプレス")]
    [InlineData("ショートカウンター")]
    [InlineData("高い位置で奪ってショートカウンター")]
    public void IsSuggestedBy_PhraseContainsKeyword_IsTrue(string phrase) =>
        PressingTag().IsSuggestedBy(phrase).ShouldBeTrue();

    [Theory]
    [InlineData("ｶｳﾝﾀｰ")] // 半角カタカナ
    [InlineData("ＣＫからの失点")] // 全角の英字
    [InlineData("ck")] // 小文字
    public void IsSuggestedBy_IgnoresWidthAndCase(string phrase)
    {
        var tag = Tag.Create(Make.NameOf("セットプレー"), TagKind.Good, KeywordsOf("カウンター", "CK"));

        tag.IsSuggestedBy(phrase).ShouldBeTrue();
    }

    [Fact]
    public void IsSuggestedBy_KeywordWrittenInFullWidth_MatchesHalfWidthPhrase()
    {
        var tag = Tag.Create(Make.NameOf("セットプレー"), TagKind.Good, KeywordsOf("ＣＫ"));

        tag.IsSuggestedBy("CK").ShouldBeTrue();
    }

    [Theory]
    [InlineData("ビルドアップ")]
    [InlineData("プレ")] // キーワードの一部だけ
    [InlineData("")]
    public void IsSuggestedBy_PhraseWithoutNameOrKeyword_IsFalse(string phrase) =>
        PressingTag().IsSuggestedBy(phrase).ShouldBeFalse();

    [Fact]
    public void IsSuggestedBy_InactiveTag_IsFalse()
    {
        var tag = PressingTag();
        tag.Deactivate();

        tag.IsSuggestedBy("ハイプレス").ShouldBeFalse();
    }

    // ---- 正規化できない文字（.NET の Normalize が例外を出す、対になっていないサロゲートと U+FFFE）。脅威モデルの T20 ----
    // 対になっていないサロゲートは、テストのデータ（InlineData）にすると保存のときに置き換わることがあるので、コードの中に持つ

    [Fact]
    public void IsSuggestedBy_PhraseWithUnnormalizableCharacter_StillMatchesRest()
    {
        string[] phrases =
        [
            "ハイプレス\uFFFE",
            "ハイプレス\uD800", // 最後に、上位のサロゲートだけ
            "\uD800ハイプレス", // 上位のサロゲートのあとに、下位のサロゲートがない
            "\uDC00ハイプレス", // 下位のサロゲートだけ
        ];

        phrases.Where(phrase => !PressingTag().IsSuggestedBy(phrase)).ShouldBeEmpty();
    }

    [Fact]
    public void IsSuggestedBy_PhraseWithOnlyUnnormalizableCharacters_IsFalseWithoutThrowing()
    {
        string[] phrases =
        [
            "\uD800",
            "\uFFFE",
            "ハイ\uDC00プレス", // 置き換え文字が間に入るので、キーワードとは一致しない
        ];

        phrases.Where(phrase => PressingTag().IsSuggestedBy(phrase)).ShouldBeEmpty();
    }

    [Fact]
    public void IsSuggestedBy_SurrogatePairs_AreKeptAsTheyAre()
    {
        // 対になったサロゲート（BMP の外の文字）は、置き換えずにそのまま比べる。「𠮷」と「𩸽」は別の文字
        var tag = Tag.Create(Make.NameOf("𠮷"), TagKind.Good, TagKeywords.None);

        tag.IsSuggestedBy("𠮷田のゴール").ShouldBeTrue();
        tag.IsSuggestedBy("𩸽").ShouldBeFalse();
    }

    [Fact]
    public void IsSuggestedBy_NameWithUnnormalizableCharacter_DoesNotThrow()
    {
        var tag = Tag.Create(Make.NameOf("前線からのプレス\uFFFE"), TagKind.Good, TagKeywords.None);

        tag.IsSuggestedBy("ビルドアップ").ShouldBeFalse();
    }

    // ---- 置き換え文字になる文字を含む名前やキーワードは、どの語句とも一致させない ----
    // （置き換えた文字どうしが一致して、壊れた語句を何でも拾わないように）。文字は、コードの中で文字コードから作る。
    // キーワードには壊れた文字を入れられない（TagKeywords。作業指示書 3-3）ので、Domain では断らない名前で確かめる
    // （画面 S6 の名前はユースケースが MasterText で断るが、Tag は、取り込んだチーム名と同じ Name を受け取る）

    [Theory]
    [InlineData(0xFDD0)] // 非文字の範囲の始まり
    [InlineData(0xFDEF)] // 非文字の範囲の終わり
    [InlineData(0xFFFE)]
    [InlineData(0xFFFF)]
    [InlineData(0x1FFFE)]
    [InlineData(0x10FFFF)]
    public void IsSuggestedBy_NameWithNoncharacter_NeverMatches(int codePoint)
    {
        var word = "プレス" + char.ConvertFromUtf32(codePoint);
        var tag = Tag.Create(Make.NameOf(word), TagKind.Good, TagKeywords.None);

        tag.IsSuggestedBy(word).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0xFDCF)] // 非文字の範囲のすぐ前
    [InlineData(0xFDF0)] // 非文字の範囲のすぐあと
    [InlineData(0xFFFC)]
    [InlineData(0x1FFFD)]
    public void IsSuggestedBy_NameWithCharacterOutsideNoncharacters_MatchesSamePhrase(int codePoint)
    {
        var word = "プレス" + char.ConvertFromUtf32(codePoint);
        var tag = Tag.Create(Make.NameOf(word), TagKind.Good, TagKeywords.None);

        tag.IsSuggestedBy(word).ShouldBeTrue();
    }

    [Fact]
    public void IsSuggestedBy_NameWithUnpairedSurrogate_DoesNotMatchOtherBrokenPhrases()
    {
        var tag = Tag.Create(Make.NameOf("y" + (char)0xD800), TagKind.Good, TagKeywords.None);

        tag.IsSuggestedBy("y" + (char)0xDC00).ShouldBeFalse();
        tag.IsSuggestedBy("y" + (char)0xD800).ShouldBeFalse();
    }

    [Fact]
    public void IsSuggestedBy_NameWithReplacementCharacter_IsNotMatchedByName()
    {
        var tag = Tag.Create(Make.NameOf("x" + (char)0xFFFD), TagKind.Good, KeywordsOf("プレス"));

        tag.IsSuggestedBy("x" + (char)0xDC00).ShouldBeFalse();
        tag.IsSuggestedBy("プレス").ShouldBeTrue();
    }

    // 「前線からのプレス」。キーワードは「ハイプレス」と「ショートカウンター」（名前とキーワードの一致を分けて確かめるため、名前とは別の言葉にする）
    private static Tag PressingTag() =>
        Tag.Create(Make.NameOf("前線からのプレス"), TagKind.Good, KeywordsOf("ハイプレス", "ショートカウンター"));

    private static TagKeywords KeywordsOf(params string[] keywords) => TagKeywords.Create(keywords).ShouldSucceed();
}
