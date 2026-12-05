using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// D9 の最初のリスト（マイグレーションで1回だけ、表の順に ID 1〜16 で入れる。作業指示書 3-2e の 4-1 への申し送り）。
/// 行は ID 1〜16 だけを1行ずつ比べ、全件の数は見ない（同じ DB に、ほかのテストがタグを足すことがあるため）。
/// </summary>
public class InitialTagsTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // 作業指示書 D9 の表（表の順）
    public static TheoryData<int, TagKind, string, string[]> InitialTags => new()
    {
        { 1, TagKind.Good, "前線からのプレス", ["プレス", "ハイプレス", "前から", "前線から"] },
        { 2, TagKind.Good, "ショートカウンター", ["カウンター", "ショートカウンター", "高い位置で奪"] },
        { 3, TagKind.Good, "ビルドアップ", ["ビルドアップ", "組み立て", "後ろから"] },
        { 4, TagKind.Good, "サイド攻撃", ["サイド", "クロス", "ワイド", "サイド攻撃"] },
        { 5, TagKind.Good, "セットプレー", ["セットプレー", "コーナー", "CK", "フリーキック", "FK"] },
        { 6, TagKind.Good, "守備の連動", ["守備", "ブロック", "連動", "堅守"] },
        { 7, TagKind.Good, "攻守の切り替え", ["切り替え", "トランジション"] },
        { 8, TagKind.Good, "決定力", ["決定力", "決め切"] },
        { 9, TagKind.Bad, "プレスがはまらない", ["プレス", "はまらない", "剥がされ"] },
        { 10, TagKind.Bad, "ビルドアップのミス", ["ビルドアップ", "パスミス", "奪われ", "ミス"] },
        { 11, TagKind.Bad, "中盤の間延び", ["間延び", "中盤", "スペース"] },
        { 12, TagKind.Bad, "背後を取られる", ["背後", "裏", "ライン"] },
        { 13, TagKind.Bad, "セットプレーの失点", ["セットプレー", "コーナー", "CK", "失点"] },
        { 14, TagKind.Bad, "決定力不足", ["決定力", "外し", "決め切れ"] },
        { 15, TagKind.Bad, "交代策", ["交代", "采配"] },
        { 16, TagKind.Bad, "終盤の失速", ["終盤", "失速", "運動量", "足が止ま"] },
    };

    [Theory]
    [MemberData(nameof(InitialTags))]
    public async Task NewDatabase_HasTheInitialTag(int id, TagKind kind, string name, string[] keywords)
    {
        await using var scope = database.CreateScope();
        var tag = (await Tags(scope).FindAsync(new TagId(id), Ct)).ShouldNotBeNull();

        (tag.Kind, tag.Name.Value, tag.IsActive).ShouldBe((kind, name, true));
        tag.Keywords.Values.ShouldBe(keywords);
    }

    [Fact]
    public void InitialTagCount_IsTheNumberOfRowsInD9()
    {
        // 採番の始まり（Sequences.InitialTagCount + 1）と、マイグレーションで入れる行の数を結び付ける
        InitialTags.Count.ShouldBe(Sequences.InitialTagCount);
    }

    [Fact]
    public async Task TagAddedLater_GetsIdAfterTheInitialTagsAndIsSaved()
    {
        Tag tag;
        await using (var scope = database.CreateScope())
        {
            tag = Tag.Create(TestData.NewTagName(), TagKind.Good, TagKeywords.None);
            await Tags(scope).AddAsync(tag, Ct);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        tag.Id.Value.ShouldBeGreaterThan(Sequences.InitialTagCount);
        await using var other = database.CreateScope();
        (await Tags(other).FindAsync(tag.Id, Ct)).ShouldNotBeNull().Name.ShouldBe(tag.Name);
    }

    private static ITagRepository Tags(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<ITagRepository>();
}
