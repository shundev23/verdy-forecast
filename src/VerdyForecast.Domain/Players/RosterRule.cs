namespace VerdyForecast.Domain.Players;

/// <summary>
/// 選手名簿の決まり（作業指示書 3-2e）。在籍中の選手どうしで、背番号が重ならないようにする。
/// 在籍中でない選手（退団した選手）の番号は、新しい選手が付けてよいので、重なりには数えない。
/// </summary>
public static class RosterRule
{
    /// <summary>
    /// 登録か変更をしたあとの選手（背番号と、在籍中かどうか）の背番号が、ほかの在籍中の選手と重なるか。
    /// changing は変える選手（登録のときは null）。保存したあとに在籍中でないなら、重なりは見ない。
    /// 変える選手が、在籍中のまま背番号も変えないなら、重なりは見ない（前からある重なりで、名前の直しなど、ほかの変更を止めないため）。
    /// それ以外のとき、変える選手自身は、今の背番号が新しい番号と違うか、在籍中でないので、名簿に入っていても重なりに数えられない。
    /// </summary>
    public static bool IsShirtNumberTaken(IEnumerable<Player> roster, Player? changing, ShirtNumber shirtNumber, bool isActive)
    {
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(shirtNumber);
        if (!isActive || (changing is { IsActive: true } && changing.ShirtNumber == shirtNumber))
        {
            return false;
        }

        return roster.Any(p => p.IsActive && p.ShirtNumber == shirtNumber);
    }
}
