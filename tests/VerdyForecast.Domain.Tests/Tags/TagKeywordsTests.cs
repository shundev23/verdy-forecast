using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Tags;

public class TagKeywordsTests
{
    [Fact]
    public void Create_TrimsAndKeepsOrder()
    {
        var keywords = TagKeywords.Create([" プレス ", "ハイプレス"]).ShouldSucceed();

        keywords.Values.ShouldBe(["プレス", "ハイプレス"]);
    }

    [Fact]
    public void Create_Empty_HasNoKeywords() =>
        TagKeywords.Create([]).ShouldSucceed().Values.ShouldBeEmpty();

    [Fact]
    public void None_HasNoKeywords() => TagKeywords.None.Values.ShouldBeEmpty();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Create_BlankKeyword_FailsWithKeywordRequired(string? keyword) =>
        TagKeywords.Create(["プレス", keyword]).ShouldFailWith(TagErrors.KeywordRequired);

    [Fact]
    public void Create_MaxLengthKeyword_Succeeds() =>
        TagKeywords.Create([new string('あ', 20)]).ShouldSucceed();

    [Fact]
    public void Create_TooLongKeyword_FailsWithKeywordTooLong() =>
        TagKeywords.Create([new string('あ', 21)]).ShouldFailWith(TagErrors.KeywordTooLong);

    [Fact]
    public void Create_LengthIsCountedAfterTrimming() =>
        TagKeywords.Create(["  " + new string('あ', 20) + "  "]).ShouldSucceed();

    [Fact]
    public void Create_MaxCount_Succeeds() =>
        TagKeywords.Create(Distinct(10)).ShouldSucceed().Values.Count.ShouldBe(10);

    [Fact]
    public void Create_TooMany_FailsWithTooManyKeywords() =>
        TagKeywords.Create(Distinct(11)).ShouldFailWith(TagErrors.TooManyKeywords);

    [Fact]
    public void Create_SameKeywordsDifferingOnlyInWidthOrCase_AreMergedIntoFirst()
    {
        var keywords = TagKeywords.Create(["CK", "ＣＫ", "ck", "ｺｰﾅｰ", "コーナー"]).ShouldSucceed();

        keywords.Values.ShouldBe(["CK", "ｺｰﾅｰ"]);
    }

    [Fact]
    public void Create_CountIncludesDuplicates()
    {
        // 入れた数で数える（画面で入れられる数と同じ決まり。作業指示書 3-3）。同じものをまとめると10個でも、11個入れたら断る
        var values = Distinct(10).Append("キーワード1").ToArray();

        TagKeywords.Create(values).ShouldFailWith(TagErrors.TooManyKeywords);
    }

    [Fact]
    public void Create_TooMany_IsCheckedBeforeEachKeyword()
    {
        // 多すぎる一覧は、1つずつ確かめる前に断る（空のキーワードが先にあっても、数のエラーにする）
        string?[] values = [null, .. Distinct(10)];

        TagKeywords.Create(values).ShouldFailWith(TagErrors.TooManyKeywords);
    }

    [Fact]
    public void Create_KeywordWithInvisibleCharacter_FailsWithKeywordInvalidCharacter() =>
        TagKeywords.Create(["プレス", "ハイ" + (char)0x200B + "プレス"]).ShouldFailWith(TagErrors.KeywordInvalidCharacter);

    [Fact]
    public void Create_KeywordWithUnpairedSurrogate_FailsWithKeywordInvalidCharacter() =>
        TagKeywords.Create(["プレス", "y" + (char)0xD800]).ShouldFailWith(TagErrors.KeywordInvalidCharacter);

    [Fact]
    public void Create_CharactersAreCheckedAfterTrimming()
    {
        // 前後の空白（タブや改行も空白に数える）は除いてから確かめる。ゼロ幅スペースは空白に数えないので、前にあっても断る
        TagKeywords.Create(["\tプレス\n"]).ShouldSucceed().Values.ShouldBe(["プレス"]);
        TagKeywords.Create([(char)0x200B + "プレス"]).ShouldFailWith(TagErrors.KeywordInvalidCharacter);
    }

    [Fact]
    public void Create_TooLongKeywordWithInvisibleCharacter_FailsWithKeywordTooLongFirst() =>
        TagKeywords.Create([new string('あ', 20) + (char)0x200B]).ShouldFailWith(TagErrors.KeywordTooLong);

    [Theory]
    [InlineData(new[] { "プレス", "ハイプレス" }, new[] { "プレス", "ハイプレス" }, true)]
    [InlineData(new string[0], new string[0], true)]
    [InlineData(new[] { "プレス", "ハイプレス" }, new[] { "ハイプレス", "プレス" }, false)]
    [InlineData(new[] { "CK" }, new[] { "ck" }, false)]
    [InlineData(new[] { "CK" }, new[] { "ＣＫ" }, false)]
    [InlineData(new[] { "プレス" }, new[] { "プレス", "ハイプレス" }, false)]
    [InlineData(new[] { "プレス", "ハイプレス" }, new[] { "プレス" }, false)]
    public void SameAs_ComparesValuesInOrderExactly(string[] left, string[] right, bool same)
    {
        // マスタの変更で「今と同じ」かを決める。書き方（全角と半角、大文字と小文字）や順番の直しも、違いとみなす
        KeywordsOf(left).SameAs(KeywordsOf(right)).ShouldBe(same);
    }

    private static TagKeywords KeywordsOf(string[] values) => TagKeywords.Create(values).ShouldSucceed();

    private static string[] Distinct(int count) => [.. Enumerable.Range(1, count).Select(i => "キーワード" + i)];
}
