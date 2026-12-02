using VerdyForecast.Application.Common;
using VerdyForecast.Application.Masters;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Tests.Masters;

/// <summary>
/// 戦術タグの変更（画面 S6）。タグ: 1「前線からのプレス」（良い。キーワードは「プレス」「ハイプレス」）、2「古いタグ」（良い、使用中でない）、
/// 3「交代策」（悪い。キーワードは「交代」）。
/// </summary>
public class ChangeTagTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_NameAndKeywords_ChangesAndSavesOnce()
    {
        // 名前とキーワードを変える。種類は変わらない（変えられない）
        var harness = HarnessWithTags();
        var atSave = WatchSave(harness, 1);

        var result = await harness.ChangeTag().ExecuteAsync(Command(1, "前からのプレス", ["プレス", "前から"], true), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        atSave.ShouldBe([("前からのプレス", TagKind.Good, "プレス|前から", true)]);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("前線からのﾌﾟﾚｽ", new[] { "プレス", "ハイプレス" }, true)]
    [InlineData("前線からのプレス", new[] { "ハイプレス", "プレス" }, true)]
    [InlineData("前線からのプレス", new[] { "プレス", "ﾊｲﾌﾟﾚｽ" }, true)]
    [InlineData("前線からのプレス", new[] { "プレス", "ハイプレス" }, false)]
    public async Task Execute_OneThingDiffers_IsChanged(string name, string[] keywords, bool isActive)
    {
        // 書き方だけの名前の直し（自分自身とは重ならない）、キーワードの順番や書き方の直し、使用中でなくすることも、変更として保存する
        var harness = HarnessWithTags();
        var atSave = WatchSave(harness, 1);

        var result = await harness.ChangeTag().ExecuteAsync(Command(1, name, keywords, isActive), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        atSave.ShouldBe([(name, TagKind.Good, string.Join("|", keywords), isActive)]);
    }

    [Fact]
    public async Task Execute_SameContent_ReturnsUnchangedAndSavesNothing()
    {
        var harness = HarnessWithTags();

        var result = await harness.ChangeTag().ExecuteAsync(Command(1, "前線からのプレス", ["プレス", "ハイプレス"], true), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
        ShouldHaveSavedNothing(harness);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Execute_ReadAndSaveAgain_ReturnsUnchanged(int tagId)
    {
        // 画面 S6 が、マスタの取得で読んだ値をそのまま送り返しても、何も変わらない（使用中のタグと、使用中でないタグ）
        var harness = HarnessWithTags();
        var shown = (await harness.GetMasters().ExecuteAsync(Ct)).Tags.Single(t => t.TagId.Value == tagId);

        var result = await harness.ChangeTag().ExecuteAsync(new ChangeTagCommand(shown.TagId, shown.Name.Value, shown.Keywords, shown.IsActive), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_Reactivate_IsChanged()
    {
        // 昔のタグは、作り直さずに使用中に戻す。保存の時点で、使用中に戻っている
        var harness = HarnessWithTags();
        var atSave = WatchSave(harness, 2);

        var result = await harness.ChangeTag().ExecuteAsync(Command(2, "古いタグ", [], true), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        atSave.ShouldBe([("古いタグ", TagKind.Good, string.Empty, true)]);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Theory]
    [InlineData(1, "古いタグ")]
    [InlineData(2, "前線からのﾌﾟﾚｽ")]
    public async Task Execute_NameOfAnotherTagOfSameKind_FailsAndKeepsTag(int tagId, string name)
    {
        // 同じ種類のほかのタグ（使用中でないタグも含む）と、書き方の違いだけの名前も同じとみなす
        var harness = HarnessWithTags();
        var tag = harness.Tags.Items.Single(t => t.Id.Value == tagId);
        var before = StateOf(tag);

        var result = await harness.ChangeTag().ExecuteAsync(Command(tagId, name, ["変えた"], !tag.IsActive), Ct);

        result.ShouldFailWith(TagErrors.NameTaken);
        StateOf(tag).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NameOfTagOfOtherKind_IsChanged()
    {
        // 悪いタグ（3）の名前を、良いタグ（1）と同じにしてもよい
        var harness = HarnessWithTags();

        var result = await harness.ChangeTag().ExecuteAsync(Command(3, "前線からのプレス", ["交代"], true), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Tags.Items.Single(t => t.Id.Value == 3).Kind.ShouldBe(TagKind.Bad);
    }

    [Theory]
    [InlineData(" ", "プレス")]
    [InlineData("前からのプレス", "")]
    public async Task Execute_InvalidValue_FailsAndKeepsTag(string name, string keyword)
    {
        var harness = HarnessWithTags();
        var tag = harness.Tags.Items.Single(t => t.Id.Value == 1);
        var before = StateOf(tag);

        var result = await harness.ChangeTag().ExecuteAsync(Command(1, name, [keyword], false), Ct);

        result.ShouldFailWith(name.Trim().Length == 0 ? CommonErrors.NameRequired : TagErrors.KeywordRequired);
        StateOf(tag).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NameWithInvisibleCharacter_FailsAndKeepsTag()
    {
        // 画面 S6 の名前とキーワードには、見えない文字と壊れた文字は使えない（Domain の MasterText。作業指示書 3-3）
        var harness = HarnessWithTags();
        var tag = harness.Tags.Items.Single(t => t.Id.Value == 1);
        var before = StateOf(tag);

        var result = await harness.ChangeTag().ExecuteAsync(Command(1, "前線からの" + (char)0x200B + "プレス", ["プレス"], true), Ct);

        result.ShouldFailWith(CommonErrors.NameInvalidCharacter);
        StateOf(tag).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_KeywordWithInvisibleCharacter_FailsAndKeepsTag()
    {
        var harness = HarnessWithTags();
        var tag = harness.Tags.Items.Single(t => t.Id.Value == 1);
        var before = StateOf(tag);

        // 名前も、同じ種類のほかのタグと重なっている。文字の決まりは名前の重なりより先に確かめるので、409 ではなく 400 になる（作業指示書 3-3）
        var result = await harness.ChangeTag().ExecuteAsync(Command(1, "古いタグ", ["プレス" + (char)0xFEFF], true), Ct);

        result.ShouldFailWith(TagErrors.KeywordInvalidCharacter);
        StateOf(tag).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NullKeywordsForUnknownTag_FailsWithInvalidInputBeforeReading()
    {
        // 入力の形の誤り（作業指示書 3-3）。タグを読む前に断る（読んでいれば tag.notFound になる）
        var harness = HarnessWithTags();

        (await harness.ChangeTag().ExecuteAsync(Command(99, "タグ", null!, true), Ct)).ShouldFailWith(ApplicationErrors.InvalidInput);

        harness.Tags.ReadCalls.ShouldBe(0);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NullKeywordElementForUnknownTag_FailsWithInvalidInputBeforeReading()
    {
        // 一覧の要素の null も、入力の形の誤り（API の入口の JSON の設定では断れないため。作業指示書 3-3）
        var harness = HarnessWithTags();

        (await harness.ChangeTag().ExecuteAsync(Command(99, "タグ", ["プレス", null!], true), Ct)).ShouldFailWith(ApplicationErrors.InvalidInput);

        harness.Tags.ReadCalls.ShouldBe(0);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_TagNotFound_Fails()
    {
        var harness = HarnessWithTags();

        (await harness.ChangeTag().ExecuteAsync(Command(99, "タグ", [], true), Ct)).ShouldFailWith(ApplicationErrors.TagNotFound);

        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NullCommand_Throws() =>
        (await Should.ThrowAsync<ArgumentNullException>(() => new Harness().ChangeTag().ExecuteAsync(null!, Ct))).ParamName.ShouldBe("command");

    private static Harness HarnessWithTags()
    {
        var harness = new Harness();
        var oldTag = Make.TagOf(2, "古いタグ", TagKind.Good);
        oldTag.Deactivate();
        harness.Tags.Items.AddRange([
            Make.TagOf(1, "前線からのプレス", TagKind.Good, "プレス", "ハイプレス"),
            oldTag,
            Make.TagOf(3, "交代策", TagKind.Bad, "交代"),
        ]);
        return harness;
    }

    private static ChangeTagCommand Command(int tagId, string name, IReadOnlyList<string> keywords, bool isActive) =>
        new(new TagId(tagId), name, keywords, isActive);

    private static (string Name, TagKind Kind, string Keywords, bool IsActive) StateOf(Tag tag) =>
        (tag.Name.Value, tag.Kind, string.Join("|", tag.Keywords.Values), tag.IsActive);

    // 保存の時点の、変えたタグの値（保存のあとに変えても、本番の DB には残らないため）
    private static List<(string Name, TagKind Kind, string Keywords, bool IsActive)> WatchSave(Harness harness, int tagId)
    {
        var atSave = new List<(string, TagKind, string, bool)>();
        harness.Database.OnSaving = () => atSave.Add(StateOf(harness.Tags.Items.Single(t => t.Id.Value == tagId)));
        return atSave;
    }

    private static void ShouldHaveSavedNothing(Harness harness)
    {
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }
}
