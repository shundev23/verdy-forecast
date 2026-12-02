using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Players;

namespace VerdyForecast.Application.Masters;

/// <summary>選手を名簿に登録する入力（画面 S6）。</summary>
/// <param name="Name">名前（見えない文字と壊れた文字は使えない。Domain の <see cref="MasterText"/>。作業指示書 3-3）。</param>
/// <param name="ShirtNumber">背番号（1〜99）。</param>
/// <param name="Position">ポジション。</param>
/// <param name="IsActive">在籍中か（今の選手は true。前のシーズンの試合のレビューのために、もういない選手を入れるときは false）。</param>
public sealed record RegisterPlayerCommand(string Name, int ShirtNumber, Position Position, bool IsActive);

/// <summary>
/// 選手を名簿に登録する（画面 S6。作業指示書 3-2e）。入力をすべて確かめてから登録して、1回だけ保存し、足したときに決まった選手の ID を返す。
/// 在籍中の選手どうしで、背番号は重ならない（Domain の <see cref="RosterRule"/>）。
/// 同じ人がチームに戻ったとき（期限付き移籍からの復帰など）は、新しく登録せず、前の選手を在籍中に戻す（<see cref="ChangePlayer"/>。1人の記録が2つに分かれないように）。
/// 名簿は自分の記録ではなくマスタなので、監査ログには入れない（脅威モデルの T14）。
/// </summary>
public sealed class RegisterPlayer(IPlayerRepository players, IUnitOfWork unitOfWork)
{
    public async Task<Result<PlayerId>> ExecuteAsync(RegisterPlayerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // 定義されていないポジションは、プログラムの誤り（API の入口が、定義された名前を1つだけ受け付ける。作業指示書 3-3 の 5-5 への申し送り）。
        // 何かを変える前に止める
        if (!Enum.IsDefined(command.Position))
        {
            throw new ArgumentOutOfRangeException(nameof(command), "定義されていないポジション（Position）が入っています。");
        }

        var name = MasterText.CreateName(command.Name);
        if (name.IsFailure)
        {
            return Result.Failure<PlayerId>(name.Error);
        }

        var shirtNumber = ShirtNumber.Create(command.ShirtNumber);
        if (shirtNumber.IsFailure)
        {
            return Result.Failure<PlayerId>(shirtNumber.Error);
        }

        var roster = await players.ListAsync(cancellationToken);
        if (RosterRule.IsShirtNumberTaken(roster, changing: null, shirtNumber.Value, command.IsActive))
        {
            return Result.Failure<PlayerId>(PlayerErrors.ShirtNumberTaken);
        }

        var player = Player.Register(name.Value, shirtNumber.Value, command.Position);
        if (!command.IsActive)
        {
            player.Deactivate();
        }

        await players.AddAsync(player, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(player.Id);
    }
}
