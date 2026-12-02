using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Players;

namespace VerdyForecast.Application.Masters;

/// <summary>名簿の選手を変える入力（画面 S6）。毎回、選手の全体を送る（送らなかった項目を、今の値のままにする作りにはしない）。</summary>
/// <param name="PlayerId">変える選手。</param>
/// <param name="Name">名前（見えない文字と壊れた文字は使えない。Domain の <see cref="MasterText"/>。作業指示書 3-3）。</param>
/// <param name="ShirtNumber">背番号（1〜99）。</param>
/// <param name="Position">ポジション。</param>
/// <param name="IsActive">在籍中か。</param>
public sealed record ChangePlayerCommand(PlayerId PlayerId, string Name, int ShirtNumber, Position Position, bool IsActive);

/// <summary>
/// 名簿の選手を変える（名前、背番号、ポジション、在籍中かどうか。画面 S6。作業指示書 3-2e）。選手は消せない（在籍中でなくする）。
/// 名前の変更は、言い回しの直しだけに使う（過去のレビューの表示も変わるため。別の人なら、新しく登録して、前の選手を在籍中でなくする）。
/// ポジションと背番号を変えると、過去の試合のレビューを保存し直したときに、参考点と自動の MVP が今の名簿で計算し直される（作業指示書 3-2d）。
/// 在籍中の選手どうしで、背番号は重ならない（Domain の <see cref="RosterRule"/>。在籍中に戻すときも確かめる）。
/// 入力をすべて確かめてから変え、変えたときだけ1回保存する。今と同じ内容なら、何もしない。監査ログには入れない（脅威モデルの T14）。
/// </summary>
public sealed class ChangePlayer(IPlayerRepository players, IUnitOfWork unitOfWork)
{
    public async Task<Result<SaveKind>> ExecuteAsync(ChangePlayerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // 定義されていないポジションは、プログラムの誤り（API の入口が、定義された名前を1つだけ受け付ける。作業指示書 3-3 の 5-5 への申し送り）。
        // 何かを変える前に止める
        if (!Enum.IsDefined(command.Position))
        {
            throw new ArgumentOutOfRangeException(nameof(command), "定義されていないポジション（Position）が入っています。");
        }

        var player = await players.FindAsync(command.PlayerId, cancellationToken);
        if (player is null)
        {
            return Result.Failure<SaveKind>(ApplicationErrors.PlayerNotFound);
        }

        var name = MasterText.CreateName(command.Name);
        if (name.IsFailure)
        {
            return Result.Failure<SaveKind>(name.Error);
        }

        var shirtNumber = ShirtNumber.Create(command.ShirtNumber);
        if (shirtNumber.IsFailure)
        {
            return Result.Failure<SaveKind>(shirtNumber.Error);
        }

        var roster = await players.ListAsync(cancellationToken);
        if (RosterRule.IsShirtNumberTaken(roster, player, shirtNumber.Value, command.IsActive))
        {
            return Result.Failure<SaveKind>(PlayerErrors.ShirtNumberTaken);
        }

        // 1文字も違わないときだけ、今と同じとみなす（名前と背番号は record なので、値で比べる）
        if (player.Name == name.Value
            && player.ShirtNumber == shirtNumber.Value
            && player.Position == command.Position
            && player.IsActive == command.IsActive)
        {
            return Result.Success(SaveKind.Unchanged);
        }

        player.Update(name.Value, shirtNumber.Value, command.Position);
        if (command.IsActive)
        {
            player.Activate();
        }
        else
        {
            player.Deactivate();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(SaveKind.Changed);
    }
}
