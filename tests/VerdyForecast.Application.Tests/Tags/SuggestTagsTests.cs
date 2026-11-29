using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Tests.Tags;

/// <summary>
/// マスタ: 1「前線からのプレス」（キーワード: プレス、ハイプレス）、2「セットプレーの失点」（キーワード: セットプレー、CK）、
/// 3「ビルドアップ」（キーワードなし）、4「古いタグ」（キーワード: 古い。使用中でない）。
/// </summary>
public class SuggestTagsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_PhrasesMatchNamesOrKeywords_ReturnsMatchingTagsInIdOrder()
    {
        var harness = HarnessWithTags();
        harness.Suggester.Response = Phrases("CK", "ハイプレス");

        var result = await harness.SuggestTags().ExecuteAsync("前半はハイプレスが効いたが、CK から失点した。", Ct);

        result.TagIds.ShouldBe([new TagId(1), new TagId(2)]);
        result.SuggesterAvailable.ShouldBeTrue();
        harness.Suggester.ReceivedMemos.ShouldBe(["前半はハイプレスが効いたが、CK から失点した。"]);
    }

    [Fact]
    public async Task Execute_PhraseContainsTagName_ReturnsTag()
    {
        var harness = HarnessWithTags();
        harness.Suggester.Response = Phrases("後ろからのビルドアップ");

        var result = await harness.SuggestTags().ExecuteAsync("後ろからのビルドアップが安定した。", Ct);

        result.TagIds.ShouldBe([new TagId(3)]);
    }

    [Fact]
    public async Task Execute_PhrasesNotInMaster_AreIgnored()
    {
        // AI の応答は信用しない入力。マスタにないものは候補にしない（脅威モデルの T20）
        var harness = HarnessWithTags();
        harness.Suggester.Response = Phrases("<script>alert(1)</script>", "新しい戦術", string.Empty);

        var result = await harness.SuggestTags().ExecuteAsync("知らない言葉だけのメモ。", Ct);

        result.TagIds.ShouldBeEmpty();
        result.SuggesterAvailable.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_NullPhraseInResponse_IsSkipped()
    {
        var harness = HarnessWithTags();
        harness.Suggester.Response = Phrases(null!, "プレス");

        var result = await harness.SuggestTags().ExecuteAsync("プレスがはまった。", Ct);

        result.TagIds.ShouldBe([new TagId(1)]);
    }

    [Fact]
    public async Task Execute_UnnormalizablePhrases_DoNotBreakOtherCandidates()
    {
        // 対になっていないサロゲートや U+FFFE が入った語句があっても落ちず、ほかの語句の候補は出る
        var harness = HarnessWithTags();
        harness.Suggester.Response = Phrases("\uD800", "x\uFFFE", "ハイプレス");

        var result = await harness.SuggestTags().ExecuteAsync("ハイプレスがはまった。", Ct);

        result.TagIds.ShouldBe([new TagId(1)]);
        result.SuggesterAvailable.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_PhraseMatchesInactiveTag_IsNotSuggested()
    {
        var harness = HarnessWithTags();
        harness.Suggester.Response = Phrases("古いやり方");

        var result = await harness.SuggestTags().ExecuteAsync("古いやり方に戻った。", Ct);

        result.TagIds.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_SuggesterUnavailable_ReturnsNoCandidatesAndSaysSo()
    {
        var harness = HarnessWithTags();
        harness.Suggester.Response = Result.Failure<IReadOnlyList<string>>(PortErrors.TagSuggesterUnavailable);

        var result = await harness.SuggestTags().ExecuteAsync("プレスがはまった。", Ct);

        result.TagIds.ShouldBeEmpty();
        result.SuggesterAvailable.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n ")]
    public async Task Execute_EmptyMemo_DoesNotCallSuggester(string? memo)
    {
        var harness = HarnessWithTags();
        harness.Suggester.Response = Phrases("プレス");

        var result = await harness.SuggestTags().ExecuteAsync(memo, Ct);

        result.TagIds.ShouldBeEmpty();
        result.SuggesterAvailable.ShouldBeTrue();
        harness.Suggester.ReceivedMemos.ShouldBeEmpty();
    }

    private static Harness HarnessWithTags()
    {
        var harness = new Harness();
        var oldTag = Make.TagOf(4, "古いタグ", TagKind.Good, "古い");
        oldTag.Deactivate();

        // ID の順を確かめるため、マスタの並びは ID の順にしない
        harness.Tags.Items.AddRange([
            Make.TagOf(2, "セットプレーの失点", TagKind.Bad, "セットプレー", "CK"),
            Make.TagOf(1, "前線からのプレス", TagKind.Good, "プレス", "ハイプレス"),
            Make.TagOf(3, "ビルドアップ", TagKind.Good),
            oldTag,
        ]);
        return harness;
    }

    private static Result<IReadOnlyList<string>> Phrases(params string[] phrases) => Result.Success<IReadOnlyList<string>>(phrases);
}
