using VerdyForecast.Application.Masters;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Players;

namespace VerdyForecast.Application.Tests.Masters;

/// <summary>選手の登録（画面 S6）。名簿: 選手1は背番号10（在籍中）、選手2は背番号11（在籍中でない。退団した選手）。</summary>
public class RegisterPlayerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Execute_NewPlayer_RegistersAndReturnsNewId(bool isActive)
    {
        // 在籍中でない選手としても登録できる（前のシーズンの試合のレビューのために、もういない選手を入れるとき）
        var harness = HarnessWithRoster();
        var atSave = WatchSave(harness);

        var id = (await harness.RegisterPlayer().ExecuteAsync(new RegisterPlayerCommand("新しい選手", 9, Position.Forward, isActive), Ct)).ShouldSucceed();

        id.ShouldBe(new PlayerId(3));
        atSave.ShouldBe([("新しい選手", 9, Position.Forward, isActive)]);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(10, true, false)]
    [InlineData(11, true, true)]
    [InlineData(10, false, true)]
    public async Task Execute_ShirtNumber_CanBeTakenOnlyIfNoActivePlayerHasIt(int shirtNumber, bool isActive, bool registered)
    {
        // 在籍中の選手1の番号（10）は、在籍中の選手としては使えない。退団した選手2の番号（11）は使える
        var harness = HarnessWithRoster();

        var result = await harness.RegisterPlayer().ExecuteAsync(new RegisterPlayerCommand("新しい選手", shirtNumber, Position.Forward, isActive), Ct);

        if (registered)
        {
            result.ShouldSucceed();
            harness.Players.Items.Count.ShouldBe(3);
        }
        else
        {
            result.ShouldFailWith(PlayerErrors.ShirtNumberTaken);
            ShouldHaveAddedNothing(harness);
        }
    }

    [Theory]
    [InlineData(" ", 9)]
    [InlineData("選手", 100)]
    public async Task Execute_InvalidValue_FailsAndAddsNothing(string name, int shirtNumber)
    {
        var harness = HarnessWithRoster();

        var result = await harness.RegisterPlayer().ExecuteAsync(new RegisterPlayerCommand(name, shirtNumber, Position.Forward, true), Ct);

        result.ShouldFailWith(name.Trim().Length == 0 ? CommonErrors.NameRequired : PlayerErrors.ShirtNumberOutOfRange);
        ShouldHaveAddedNothing(harness);
    }

    [Fact]
    public async Task Execute_NameWithInvisibleCharacter_FailsAndAddsNothing()
    {
        // 画面 S6 の名前には、見えない文字と壊れた文字は使えない（Domain の MasterText。作業指示書 3-3）
        var harness = HarnessWithRoster();

        var result = await harness.RegisterPlayer().ExecuteAsync(new RegisterPlayerCommand("新しい" + (char)0x200B + "選手", 9, Position.Forward, true), Ct);

        result.ShouldFailWith(CommonErrors.NameInvalidCharacter);
        ShouldHaveAddedNothing(harness);
    }

    [Fact]
    public async Task Execute_UndefinedPosition_ThrowsBeforeAdding()
    {
        // 定義されていないポジションは、プログラムの誤り
        var harness = HarnessWithRoster();

        var thrown = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => harness.RegisterPlayer().ExecuteAsync(new RegisterPlayerCommand("新しい選手", 9, (Position)99, true), Ct));

        thrown.ParamName.ShouldBe("command");
        ShouldHaveAddedNothing(harness);
    }

    [Fact]
    public async Task Execute_NullCommand_Throws() =>
        (await Should.ThrowAsync<ArgumentNullException>(() => new Harness().RegisterPlayer().ExecuteAsync(null!, Ct))).ParamName.ShouldBe("command");

    private static Harness HarnessWithRoster()
    {
        var harness = new Harness();
        var departed = Make.PlayerOf(2, Position.Defender, shirtNumber: 11);
        departed.Deactivate();
        harness.Players.Items.AddRange([Make.PlayerOf(1, Position.Midfielder, shirtNumber: 10), departed]);
        return harness;
    }

    // 保存の時点の、足した選手（名前、背番号、ポジション、在籍中か）
    private static List<(string Name, int ShirtNumber, Position Position, bool IsActive)> WatchSave(Harness harness)
    {
        var atSave = new List<(string, int, Position, bool)>();
        harness.Database.OnSaving = () => atSave.AddRange(harness.Players.Items.Skip(2).Select(p => (p.Name.Value, p.ShirtNumber.Value, p.Position, p.IsActive)));
        return atSave;
    }

    private static void ShouldHaveAddedNothing(Harness harness)
    {
        harness.Players.Items.Count.ShouldBe(2);
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }
}
