using VerdyForecast.Application.Common;
using VerdyForecast.Application.Masters;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Tests.Masters;

/// <summary>
/// 戦術タグの作成（画面 S6）。タグ: 1「前線からのプレス」（良い）、2「古いタグ」（良い、使用中でない）、3「交代策」（悪い）。
/// </summary>
public class CreateTagTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_NewTag_CreatesActiveTagAndReturnsNewId()
    {
        var harness = HarnessWithTags();
        var atSave = WatchSave(harness);

        var id = (await harness.CreateTag().ExecuteAsync(new CreateTagCommand("サイドの崩し", TagKind.Good, [" サイド ", "崩し"]), Ct)).ShouldSucceed();

        id.ShouldBe(new TagId(4));
        atSave.ShouldBe([("サイドの崩し", TagKind.Good, "サイド|崩し", true)]);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("前線からのプレス")]
    [InlineData("古いタグ")]
    [InlineData("前線からのﾌﾟﾚｽ")]
    public async Task Execute_NameOfSameKind_FailsAndAddsNothing(string name)
    {
        // 使用中でないタグ（2）の名前も使えない（昔のタグは、作り直さずに使用中に戻す）。半角カナなどの書き方の違いも、同じ名前とみなす
        var harness = HarnessWithTags();

        (await harness.CreateTag().ExecuteAsync(new CreateTagCommand(name, TagKind.Good, []), Ct)).ShouldFailWith(TagErrors.NameTaken);

        ShouldHaveAddedNothing(harness);
    }

    [Fact]
    public async Task Execute_NameOfOtherKind_Creates()
    {
        // 種類が違えば、同じ名前でもよい（種類を変えたいときは、新しいタグを作って、古いタグを使用中でなくするため）
        var harness = HarnessWithTags();
        var atSave = WatchSave(harness);

        var id = (await harness.CreateTag().ExecuteAsync(new CreateTagCommand("前線からのプレス", TagKind.Bad, []), Ct)).ShouldSucceed();

        // 入れた種類（悪かった点）のまま作る（種類はあとから変えられないので、落とすと、ずっと誤った種類のままになる）
        atSave.ShouldBe([("前線からのプレス", TagKind.Bad, string.Empty, true)]);
        harness.Tags.Items.Single(t => t.Id == id).Kind.ShouldBe(TagKind.Bad);
    }

    [Fact]
    public async Task Execute_NullCommand_Throws() =>
        (await Should.ThrowAsync<ArgumentNullException>(() => new Harness().CreateTag().ExecuteAsync(null!, Ct))).ParamName.ShouldBe("command");

    [Theory]
    [InlineData(" ", "プレス")]
    [InlineData("新しいタグ", " ")]
    public async Task Execute_InvalidValue_FailsAndAddsNothing(string name, string keyword)
    {
        var harness = HarnessWithTags();

        var result = await harness.CreateTag().ExecuteAsync(new CreateTagCommand(name, TagKind.Good, [keyword]), Ct);

        result.ShouldFailWith(name.Trim().Length == 0 ? CommonErrors.NameRequired : TagErrors.KeywordRequired);
        ShouldHaveAddedNothing(harness);
    }

    [Fact]
    public async Task Execute_NameWithInvisibleCharacter_FailsAndAddsNothing()
    {
        // 画面 S6 の名前とキーワードには、見えない文字と壊れた文字は使えない（Domain の MasterText。作業指示書 3-3）
        var harness = HarnessWithTags();

        var result = await harness.CreateTag().ExecuteAsync(new CreateTagCommand("新しい" + (char)0x200B + "タグ", TagKind.Good, []), Ct);

        result.ShouldFailWith(CommonErrors.NameInvalidCharacter);
        ShouldHaveAddedNothing(harness);
    }

    [Fact]
    public async Task Execute_KeywordWithInvisibleCharacter_FailsAndAddsNothing()
    {
        var harness = HarnessWithTags();

        // 名前も、同じ種類のタグと重なっている。文字の決まりは名前の重なりより先に確かめるので、409 ではなく 400 になる（作業指示書 3-3）
        var result = await harness.CreateTag().ExecuteAsync(
            new CreateTagCommand("前線からのプレス", TagKind.Good, ["プレス", "ハイ" + (char)0x200B + "プレス"]), Ct);

        result.ShouldFailWith(TagErrors.KeywordInvalidCharacter);
        ShouldHaveAddedNothing(harness);
    }

    [Fact]
    public async Task Execute_ElevenKeywordsIncludingDuplicate_FailsAndAddsNothing()
    {
        // キーワードは、入れた数で10個まで（同じものも数える。作業指示書 3-3）
        var harness = HarnessWithTags();
        string[] keywords = [.. Enumerable.Range(1, 10).Select(i => "キーワード" + i), "キーワード1"];

        var result = await harness.CreateTag().ExecuteAsync(new CreateTagCommand("新しいタグ", TagKind.Good, keywords), Ct);

        result.ShouldFailWith(TagErrors.TooManyKeywords);
        ShouldHaveAddedNothing(harness);
    }

    [Fact]
    public async Task Execute_NullKeywords_FailsWithInvalidInputBeforeReading()
    {
        // 入力の形の誤り（作業指示書 3-3）。マスタを読む前に断る（読んでいれば、名前の重なりで tag.nameTaken になる）
        var harness = HarnessWithTags();

        var result = await harness.CreateTag().ExecuteAsync(new CreateTagCommand("前線からのプレス", TagKind.Good, null!), Ct);

        result.ShouldFailWith(ApplicationErrors.InvalidInput);
        harness.Tags.ReadCalls.ShouldBe(0);
        ShouldHaveAddedNothing(harness);
    }

    [Fact]
    public async Task Execute_NullKeywordElement_FailsWithInvalidInputBeforeReading()
    {
        // 一覧の要素の null も、入力の形の誤り（API の入口の JSON の設定では断れないため。作業指示書 3-3）
        var harness = HarnessWithTags();

        var result = await harness.CreateTag().ExecuteAsync(new CreateTagCommand("前線からのプレス", TagKind.Good, ["プレス", null!]), Ct);

        result.ShouldFailWith(ApplicationErrors.InvalidInput);
        harness.Tags.ReadCalls.ShouldBe(0);
        ShouldHaveAddedNothing(harness);
    }

    [Fact]
    public async Task Execute_UndefinedKind_ThrowsBeforeAdding()
    {
        // 定義されていない種類は、プログラムの誤り
        var harness = HarnessWithTags();

        var thrown = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => harness.CreateTag().ExecuteAsync(new CreateTagCommand("新しいタグ", (TagKind)99, []), Ct));

        thrown.ParamName.ShouldBe("command");
        ShouldHaveAddedNothing(harness);
    }

    private static Harness HarnessWithTags()
    {
        var harness = new Harness();
        var oldTag = Make.TagOf(2, "古いタグ", TagKind.Good);
        oldTag.Deactivate();
        harness.Tags.Items.AddRange([Make.TagOf(1, "前線からのプレス", TagKind.Good, "プレス"), oldTag, Make.TagOf(3, "交代策", TagKind.Bad, "交代")]);
        return harness;
    }

    // 保存の時点の、足したタグ（名前、種類、キーワード、使用中か）
    private static List<(string Name, TagKind Kind, string Keywords, bool IsActive)> WatchSave(Harness harness)
    {
        var atSave = new List<(string, TagKind, string, bool)>();
        harness.Database.OnSaving = () =>
            atSave.AddRange(harness.Tags.Items.Skip(3).Select(t => (t.Name.Value, t.Kind, string.Join("|", t.Keywords.Values), t.IsActive)));
        return atSave;
    }

    private static void ShouldHaveAddedNothing(Harness harness)
    {
        harness.Tags.Items.Count.ShouldBe(3);
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }
}
