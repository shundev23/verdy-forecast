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
        TagKeywords.Create([new string('あ', TagKeywords.MaxLength)]).ShouldSucceed();

    [Fact]
    public void Create_TooLongKeyword_FailsWithKeywordTooLong() =>
        TagKeywords.Create([new string('あ', TagKeywords.MaxLength + 1)]).ShouldFailWith(TagErrors.KeywordTooLong);

    [Fact]
    public void Create_LengthIsCountedAfterTrimming() =>
        TagKeywords.Create(["  " + new string('あ', TagKeywords.MaxLength) + "  "]).ShouldSucceed();

    [Fact]
    public void Create_MaxCount_Succeeds() =>
        TagKeywords.Create(Distinct(TagKeywords.MaxCount)).ShouldSucceed().Values.Count.ShouldBe(TagKeywords.MaxCount);

    [Fact]
    public void Create_TooMany_FailsWithTooManyKeywords() =>
        TagKeywords.Create(Distinct(TagKeywords.MaxCount + 1)).ShouldFailWith(TagErrors.TooManyKeywords);

    [Fact]
    public void Create_SameKeywordsDifferingOnlyInWidthOrCase_AreMergedIntoFirst()
    {
        var keywords = TagKeywords.Create(["CK", "ＣＫ", "ck", "ｺｰﾅｰ", "コーナー"]).ShouldSucceed();

        keywords.Values.ShouldBe(["CK", "ｺｰﾅｰ"]);
    }

    [Fact]
    public void Create_CountIsCheckedAfterMerging()
    {
        // 11個入れても、同じものをまとめると10個なので、通る
        var values = Distinct(TagKeywords.MaxCount).Append("キーワード1").ToArray();

        TagKeywords.Create(values).ShouldSucceed().Values.Count.ShouldBe(TagKeywords.MaxCount);
    }

    [Fact]
    public void Create_KeywordsWithUnnormalizableCharacters_AreComparedWithoutThrowing()
    {
        // 同じかどうかを比べるときに正規化するが、対になっていないサロゲートや U+FFFE があっても落ちない
        var keywords = TagKeywords.Create(["プレス", "x\uFFFE", "x\uFFFE", "y\uD800"]).ShouldSucceed();

        keywords.Values.ShouldBe(["プレス", "x\uFFFE", "y\uD800"]);
    }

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
