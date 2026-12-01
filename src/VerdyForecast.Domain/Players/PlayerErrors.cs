using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Players;

/// <summary>選手に関する失敗。</summary>
public static class PlayerErrors
{
    public static readonly DomainError ShirtNumberOutOfRange = new("player.shirtNumberOutOfRange", "背番号は1〜99にしてください。");

    /// <summary>ほかの在籍中の選手が、その背番号を付けている（<see cref="RosterRule"/>）。今の名簿の状態によるので、API では 409 にする。</summary>
    public static readonly DomainError ShirtNumberTaken =
        new("player.shirtNumberTaken", "その背番号は、在籍中のほかの選手が付けています。先にその選手の背番号を変えるか、在籍中でなくしてください。");
}
