using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// 戦術タグのリポジトリが、3-1 のポートの約束を、本物の SQL Server で守るか。キーワードは改行で区切った1列に持つ（作業指示書の「4-1b の方針で決めたこと」）。
/// D9 の最初のリストの行は、InitialTagsTests で確かめる（ここでは D9 の行を変えない）。
/// </summary>
public class TagRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    // 区切りに使わない「,」「、」と、中の空白を含むもの（区切りは改行だけ）
    private static readonly string[] _keywordsWithPunctuation = ["前から, 奪う", "高い位置、で奪", "サイド 攻撃", "ＣＫ"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AddAsync_DecidesIdAfterInitialTagsBeforeSave_AndSearchesReturnTheUnsavedTag()
    {
        await using var scope = database.CreateScope();
        var tags = Tags(scope);
        var tag = Tag.Create(TestData.NewTagName(), TagKind.Good, TagKeywords.None);

        await tags.AddAsync(tag, Ct);

        tag.Id.Value.ShouldBeGreaterThan(Sequences.InitialTagCount);
        (await tags.FindAsync(tag.Id, Ct)).ShouldBeSameAs(tag);
        (await tags.ListAsync(Ct)).Count(t => ReferenceEquals(t, tag)).ShouldBe(1);
    }

    [Fact]
    public async Task AddAsync_TagWithId_Throws()
    {
        var id = await SaveTagAsync(Tag.Create(TestData.NewTagName(), TagKind.Bad, TagKeywords.None));
        await using var scope = database.CreateScope();
        var tags = Tags(scope);
        var saved = (await tags.FindAsync(id, Ct)).ShouldNotBeNull();

        var exception = await Should.ThrowAsync<ArgumentException>(() => tags.AddAsync(saved, Ct));

        exception.ParamName.ShouldBe("tag");
    }

    public static TheoryData<string[]> KeywordSets => new()
    {
        // キーワードなし（空の文字列で持つ）
        Array.Empty<string>(),

        _keywordsWithPunctuation,

        // 列の最大（20文字 × 10個 + 区切り9つ = 209文字）
        Enumerable.Range(0, TagKeywords.MaxCount).Select(i => new string((char)('あ' + i), TagKeywords.MaxLength)).ToArray(),
    };

    [Theory]
    [MemberData(nameof(KeywordSets))]
    public async Task Saved_IsFoundFromAnotherScopeWithTheSameValues(string[] keywords)
    {
        // 名前は50文字（列の最大。テストごとに違う名前）
        var name = TestData.NameOf(TestData.NewTagName().Value.PadRight(50, '名'));
        var id = await SaveTagAsync(Tag.Create(name, TagKind.Bad, TagKeywords.Create(keywords).Value));

        await using var scope = database.CreateScope();
        var tags = Tags(scope);
        var found = (await tags.FindAsync(id, Ct)).ShouldNotBeNull();

        (found.Name, found.Kind, found.IsActive).ShouldBe((name, TagKind.Bad, true));
        found.Keywords.Values.ShouldBe(keywords);
        (await tags.ListAsync(Ct)).Count(t => t.Id == id).ShouldBe(1);
    }

    [Fact]
    public async Task LoadedTagChanged_IsSavedBySaveChanges()
    {
        var id = await SaveTagAsync(Tag.Create(TestData.NewTagName(), TagKind.Good, TagKeywords.Create(["前の言葉"]).Value));
        var newName = TestData.NewTagName();
        await using (var scope = database.CreateScope())
        {
            var tag = (await Tags(scope).FindAsync(id, Ct)).ShouldNotBeNull();
            tag.Rename(newName);
            tag.ChangeKeywords(TagKeywords.Create(["新しい言葉", "もう1つ"]).Value);
            tag.Deactivate();
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        var found = (await Tags(other).FindAsync(id, Ct)).ShouldNotBeNull();
        (found.Name, found.IsActive).ShouldBe((newName, false));
        found.Keywords.Values.ShouldBe(["新しい言葉", "もう1つ"]);
    }

    [Fact]
    public async Task SameNameOfTheOtherKind_IsAccepted()
    {
        // 名前の一意は、同じ種類の中だけ（作業指示書 3-2e）
        var name = TestData.NewTagName();
        var good = await SaveTagAsync(Tag.Create(name, TagKind.Good, TagKeywords.None));
        var bad = await SaveTagAsync(Tag.Create(name, TagKind.Bad, TagKeywords.None));

        await using var scope = database.CreateScope();
        var tags = await Tags(scope).ListAsync(Ct);
        tags.Where(t => t.Name == name).Select(t => (t.Id, t.Kind)).ShouldBe([(good, TagKind.Good), (bad, TagKind.Bad)], ignoreOrder: true);
    }

    [Fact]
    public async Task NamesDifferingOnlyInCase_AreAcceptedByTheDatabase()
    {
        // DB の一意の索引は、文字をそのまま比べる（BIN2）。アプリの決まり（大文字と小文字の違いを無視する。TagNameRule）より厳しくしない
        var baseName = TestData.NewTagName().Value;
        await SaveTagAsync(Tag.Create(TestData.NameOf(baseName + "-press"), TagKind.Good, TagKeywords.None));

        await Should.NotThrowAsync(() => SaveTagAsync(Tag.Create(TestData.NameOf(baseName + "-PRESS"), TagKind.Good, TagKeywords.None)));
    }

    private static ITagRepository Tags(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<ITagRepository>();

    private async Task<TagId> SaveTagAsync(Tag tag)
    {
        await using var scope = database.CreateScope();
        await Tags(scope).AddAsync(tag, Ct);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        return tag.Id;
    }
}
