using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Players;

/// <summary>
/// 在籍中の選手どうしで、背番号が重ならない決まり（作業指示書 3-2e）。
/// 名簿: 選手1は背番号10（在籍中）、選手2は背番号11（在籍中でない。退団した選手）、選手3は背番号7（在籍中）。
/// </summary>
public class RosterRuleTests
{
    [Theory]
    [InlineData(10, true, true)]
    [InlineData(7, true, true)]
    [InlineData(11, true, false)]
    [InlineData(20, true, false)]
    [InlineData(10, false, false)]
    public void IsShirtNumberTaken_Register_ChecksOnlyActivePlayersWhenRegisteredActive(int shirtNumber, bool isActive, bool taken)
    {
        // 退団した選手の番号（11）は、新しい選手が付けてよい。在籍中でない選手として登録するなら、重なりは見ない
        var roster = Roster();

        RosterRule.IsShirtNumberTaken(roster, changing: null, Make.ShirtNumberOf(shirtNumber), isActive).ShouldBe(taken);
    }

    [Theory]
    [InlineData(3, 7, true, false)]
    [InlineData(3, 10, true, true)]
    [InlineData(3, 11, true, false)]
    [InlineData(3, 10, false, false)]
    [InlineData(2, 11, true, false)]
    [InlineData(2, 10, true, true)]
    [InlineData(2, 7, false, false)]
    [InlineData(1, 10, false, false)]
    public void IsShirtNumberTaken_Change_JudgesTheResult(int playerId, int shirtNumber, bool isActive, bool taken)
    {
        // 変えたあとの選手で決める。在籍中のまま番号を変えない（3 → 7）、在籍中でなくする（3 → 10 で在籍中でない）、
        // 退団した選手を、空いている番号で在籍中に戻す（2 → 11）は重ならない。在籍中に戻す番号が、ほかの在籍中の選手の番号なら重なる（2 → 10）
        var roster = Roster();
        var changing = roster.Single(p => p.Id.Value == playerId);

        RosterRule.IsShirtNumberTaken(roster, changing, Make.ShirtNumberOf(shirtNumber), isActive).ShouldBe(taken);
    }

    [Fact]
    public void IsShirtNumberTaken_ExistingDuplicate_DoesNotBlockOtherChanges()
    {
        // 前から在籍中の2人が同じ番号（決まりを作る前のデータなど）。番号を変えない変更（名前の直しなど）は止めない
        var roster = Roster();
        roster.Add(Make.PlayerOf(4, shirtNumber: 10));

        RosterRule.IsShirtNumberTaken(roster, roster[0], Make.ShirtNumberOf(10), isActive: true).ShouldBeFalse();
    }

    [Fact]
    public void IsShirtNumberTaken_ReactivatingWithOwnNumberTakenByAnother_IsTaken()
    {
        // 退団した選手2（背番号11）が戻ってきたが、そのあいだに選手5が11を付けた。番号を変えずに在籍中に戻すと重なる
        var roster = Roster();
        roster.Add(Make.PlayerOf(5, shirtNumber: 11));

        RosterRule.IsShirtNumberTaken(roster, roster[1], Make.ShirtNumberOf(11), isActive: true).ShouldBeTrue();
    }

    private static List<Player> Roster()
    {
        var departed = Make.PlayerOf(2, shirtNumber: 11);
        departed.Deactivate();
        return [Make.PlayerOf(1, shirtNumber: 10), departed, Make.PlayerOf(3, shirtNumber: 7)];
    }
}
