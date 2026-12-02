using VerdyForecast.Application.Common;
using VerdyForecast.Application.Masters;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Players;

namespace VerdyForecast.Application.Tests.Masters;

/// <summary>
/// 名簿の選手の変更（画面 S6）。名簿: 選手1は背番号10の DF（在籍中）、選手2は背番号11の MF（在籍中でない。退団した選手）、
/// 選手3は背番号7の FW（在籍中）。名前は「選手1」など。
/// </summary>
public class ChangePlayerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_NameNumberAndPosition_ChangesAndSavesOnce()
    {
        var harness = HarnessWithRoster();
        var atSave = WatchSave(harness, 3);

        var result = await harness.ChangePlayer().ExecuteAsync(Command(3, "選手三", 8, Position.Midfielder, true), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        atSave.ShouldBe([("選手三", 8, Position.Midfielder, true)]);
        ShouldBeSavedOnce(harness);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("選手３", 7, Position.Forward, true)]
    [InlineData("選手3", 7, Position.Defender, true)]
    [InlineData("選手3", 7, Position.Forward, false)]
    [InlineData("選手3", 12, Position.Forward, true)]
    public async Task Execute_OneValueDiffers_IsChanged(string name, int shirtNumber, Position position, bool isActive)
    {
        // 全角と半角だけの名前の直し、ポジションだけ、在籍中かどうかだけ、背番号だけの変更も、変更として保存する
        var harness = HarnessWithRoster();
        var atSave = WatchSave(harness, 3);

        var result = await harness.ChangePlayer().ExecuteAsync(Command(3, name, shirtNumber, position, isActive), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        atSave.ShouldBe([(name, shirtNumber, position, isActive)]);
        ShouldBeSavedOnce(harness);
    }

    [Fact]
    public async Task Execute_SameContent_ReturnsUnchangedAndSavesNothing()
    {
        var harness = HarnessWithRoster();

        var result = await harness.ChangePlayer().ExecuteAsync(Command(3, "選手3", 7, Position.Forward, true), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
        ShouldHaveSavedNothing(harness);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Execute_ReadAndSaveAgain_ReturnsUnchanged(int playerId)
    {
        // 画面 S6 が、マスタの取得で読んだ値をそのまま送り返しても、何も変わらない（在籍中の選手と、在籍中でない選手）
        var harness = HarnessWithRoster();
        var shown = (await harness.GetMasters().ExecuteAsync(Ct)).Players.Single(p => p.PlayerId.Value == playerId);

        var result = await harness.ChangePlayer().ExecuteAsync(
            new ChangePlayerCommand(shown.PlayerId, shown.Name.Value, shown.ShirtNumber.Value, shown.Position, shown.IsActive),
            Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
        ShouldHaveSavedNothing(harness);
    }

    [Theory]
    [InlineData(2, 12, true)]
    [InlineData(3, 11, true)]
    [InlineData(1, 7, false)]
    public async Task Execute_NumberFreeAmongActivePlayers_IsChanged(int playerId, int shirtNumber, bool isActive)
    {
        // 退団した選手2を、空いている番号で在籍中に戻す。選手3が、退団した選手2の番号を付ける。
        // 選手1を在籍中でなくすときは、選手3と同じ番号でもよい
        var harness = HarnessWithRoster();
        var player = harness.Players.Items.Single(p => p.Id.Value == playerId);
        var atSave = WatchSave(harness, playerId);

        var result = await harness.ChangePlayer().ExecuteAsync(Command(playerId, player.Name.Value, shirtNumber, player.Position, isActive), Ct);

        // 保存の時点で、在籍中に戻す（または在籍中でなくする）変更と背番号が入っている
        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        atSave.ShouldBe([(player.Name.Value, shirtNumber, player.Position, isActive)]);
        ShouldBeSavedOnce(harness);
    }

    [Theory]
    [InlineData(3, 10, true)]
    [InlineData(2, 10, true)]
    [InlineData(2, 7, true)]
    public async Task Execute_NumberOfAnotherActivePlayer_FailsAndKeepsPlayer(int playerId, int shirtNumber, bool isActive)
    {
        // 選手3が、在籍中の選手1の番号を付ける。退団した選手2を、在籍中の選手の番号で在籍中に戻す
        var harness = HarnessWithRoster();
        var player = harness.Players.Items.Single(p => p.Id.Value == playerId);
        var before = StateOf(player);

        var result = await harness.ChangePlayer().ExecuteAsync(Command(playerId, "変えた名前", shirtNumber, Position.Goalkeeper, isActive), Ct);

        result.ShouldFailWith(PlayerErrors.ShirtNumberTaken);
        StateOf(player).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    [Theory]
    [InlineData(" ", 7, "name")]
    [InlineData("選手三", 0, "number")]
    public async Task Execute_InvalidValue_FailsAndKeepsPlayer(string name, int shirtNumber, string invalid)
    {
        var harness = HarnessWithRoster();
        var player = harness.Players.Items.Single(p => p.Id.Value == 3);
        var before = StateOf(player);

        var result = await harness.ChangePlayer().ExecuteAsync(Command(3, name, shirtNumber, Position.Goalkeeper, false), Ct);

        result.ShouldFailWith(invalid == "name" ? CommonErrors.NameRequired : PlayerErrors.ShirtNumberOutOfRange);
        StateOf(player).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NameWithInvisibleCharacter_FailsAndKeepsPlayer()
    {
        // 画面 S6 の名前には、見えない文字と壊れた文字は使えない（Domain の MasterText。作業指示書 3-3）
        var harness = HarnessWithRoster();
        var player = harness.Players.Items.Single(p => p.Id.Value == 3);
        var before = StateOf(player);

        var result = await harness.ChangePlayer().ExecuteAsync(Command(3, "選手" + (char)0x200B + "三", 7, Position.Forward, true), Ct);

        result.ShouldFailWith(CommonErrors.NameInvalidCharacter);
        StateOf(player).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_PlayerNotFound_Fails()
    {
        var harness = HarnessWithRoster();

        (await harness.ChangePlayer().ExecuteAsync(Command(99, "選手", 30, Position.Forward, true), Ct)).ShouldFailWith(ApplicationErrors.PlayerNotFound);

        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_UndefinedPosition_ThrowsBeforeChanging()
    {
        // 定義されていないポジションは、プログラムの誤り
        var harness = HarnessWithRoster();
        var player = harness.Players.Items.Single(p => p.Id.Value == 3);
        var before = StateOf(player);

        var thrown = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => harness.ChangePlayer().ExecuteAsync(Command(3, "選手三", 8, (Position)99, true), Ct));

        thrown.ParamName.ShouldBe("command");
        StateOf(player).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NullCommand_Throws() =>
        (await Should.ThrowAsync<ArgumentNullException>(() => new Harness().ChangePlayer().ExecuteAsync(null!, Ct))).ParamName.ShouldBe("command");

    private static Harness HarnessWithRoster()
    {
        var harness = new Harness();
        var departed = Make.PlayerOf(2, Position.Midfielder, shirtNumber: 11);
        departed.Deactivate();
        harness.Players.Items.AddRange([Make.PlayerOf(1, Position.Defender, shirtNumber: 10), departed, Make.PlayerOf(3, Position.Forward, shirtNumber: 7)]);
        return harness;
    }

    private static ChangePlayerCommand Command(int playerId, string name, int shirtNumber, Position position, bool isActive) =>
        new(new PlayerId(playerId), name, shirtNumber, position, isActive);

    private static (string Name, int ShirtNumber, Position Position, bool IsActive) StateOf(Player player) =>
        (player.Name.Value, player.ShirtNumber.Value, player.Position, player.IsActive);

    // 保存の時点の、変えた選手の値（保存のあとに変えても、本番の DB には残らないため）
    private static List<(string Name, int ShirtNumber, Position Position, bool IsActive)> WatchSave(Harness harness, int playerId)
    {
        var atSave = new List<(string, int, Position, bool)>();
        harness.Database.OnSaving = () => atSave.Add(StateOf(harness.Players.Items.Single(p => p.Id.Value == playerId)));
        return atSave;
    }

    private static void ShouldBeSavedOnce(Harness harness)
    {
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    private static void ShouldHaveSavedNothing(Harness harness)
    {
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }
}
