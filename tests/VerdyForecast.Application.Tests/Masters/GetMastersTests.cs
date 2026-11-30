using VerdyForecast.Application.Masters;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Tests.Masters;

/// <summary>画面 S6 のマスタ（選手名簿と戦術タグ）。</summary>
public class GetMastersTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_NothingRegistered_ReturnsEmptyLists()
    {
        var harness = new Harness();

        var view = await harness.GetMasters().ExecuteAsync(Ct);

        view.Players.ShouldBeEmpty();
        view.Tags.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_Players_ReturnsEveryoneInShirtNumberOrderWithActiveFlag()
    {
        // 在籍中でない選手も出す。背番号の順で、同じ番号（退団した選手の番号を、新しい選手が付けたとき）なら選手の ID の順。
        // 名簿の読み出しの順（ポートでは決めていない）にはしないことを確かめるため、背番号10の2人は、ID の順に逆らって入れる
        var harness = new Harness();
        var departed = Make.PlayerOf(1, Position.Forward, shirtNumber: 10);
        departed.Deactivate();
        harness.Players.Items.AddRange([
            Make.PlayerOf(3, Position.Midfielder, shirtNumber: 10),
            Make.PlayerOf(2, Position.Goalkeeper, shirtNumber: 1),
            departed,
            Make.PlayerOf(4, Position.Defender, shirtNumber: 5),
        ]);

        var view = await harness.GetMasters().ExecuteAsync(Ct);

        view.Players.ShouldBe([
            new MasterPlayer(new PlayerId(2), Make.NameOf("選手2"), ShirtNumberOf(1), Position.Goalkeeper, IsActive: true),
            new MasterPlayer(new PlayerId(4), Make.NameOf("選手4"), ShirtNumberOf(5), Position.Defender, IsActive: true),
            new MasterPlayer(new PlayerId(1), Make.NameOf("選手1"), ShirtNumberOf(10), Position.Forward, IsActive: false),
            new MasterPlayer(new PlayerId(3), Make.NameOf("選手3"), ShirtNumberOf(10), Position.Midfielder, IsActive: true),
        ]);
    }

    [Fact]
    public async Task Execute_Tags_ReturnsAllInKindAndCreatedOrderWithKeywords()
    {
        // 使用中でないタグも出す。種類の順（良い、悪い）で、同じ種類なら作った順（タグの ID の順。D9 の表の順）。
        // 名前の順（「サイドの崩し」が先になる）、ID だけの順（悪い3と4が、良い5より先になる）、マスタの読み出しの順にはしない
        var harness = new Harness();
        var oldTag = Make.TagOf(2, "古いタグ", TagKind.Good);
        oldTag.Deactivate();
        harness.Tags.Items.AddRange([
            Make.TagOf(4, "交代策", TagKind.Bad, "交代", "采配"),
            oldTag,
            Make.TagOf(5, "サイドの崩し", TagKind.Good, "サイド"),
            Make.TagOf(3, "セットプレーの失点", TagKind.Bad, "セットプレー"),
            Make.TagOf(1, "前線からのプレス", TagKind.Good, "プレス", "ハイプレス"),
        ]);

        var view = await harness.GetMasters().ExecuteAsync(Ct);

        view.Tags.Select(t => (t.TagId.Value, t.Name.Value, t.Kind, string.Join("、", t.Keywords), t.IsActive)).ShouldBe([
            (1, "前線からのプレス", TagKind.Good, "プレス、ハイプレス", true),
            (2, "古いタグ", TagKind.Good, string.Empty, false),
            (5, "サイドの崩し", TagKind.Good, "サイド", true),
            (3, "セットプレーの失点", TagKind.Bad, "セットプレー", true),
            (4, "交代策", TagKind.Bad, "交代、采配", true),
        ]);
    }

    [Fact]
    public async Task Execute_Keywords_AreCopied()
    {
        // 返したキーワードの一覧を書き換えても、タグのキーワードは変わらない（タグの中の配列をそのまま渡さない）
        var harness = new Harness();
        var tag = Make.TagOf(1, "前線からのプレス", TagKind.Good, "プレス");
        harness.Tags.Items.Add(tag);

        var keywords = (await harness.GetMasters().ExecuteAsync(Ct)).Tags.Single().Keywords;

        keywords.ShouldNotBeSameAs(tag.Keywords.Values);
        keywords.ShouldBe(["プレス"]);
    }

    [Fact]
    public async Task Execute_WritesNothing()
    {
        var harness = new Harness();
        harness.Players.Items.Add(Make.PlayerOf(1));
        harness.Tags.Items.Add(Make.TagOf(1, "前線からのプレス", TagKind.Good));

        await harness.GetMasters().ExecuteAsync(Ct);

        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.Players.Items.Single().IsActive.ShouldBeTrue();
        harness.Tags.Items.Single().IsActive.ShouldBeTrue();
    }

    private static ShirtNumber ShirtNumberOf(int value) => ShirtNumber.Create(value).ShouldSucceed();
}
