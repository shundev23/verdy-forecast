using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Masters;

/// <summary>画面 S6 に出す、選手名簿の1人。</summary>
/// <param name="PlayerId">選手。</param>
/// <param name="Name">名前。</param>
/// <param name="ShirtNumber">背番号。</param>
/// <param name="Position">ポジション。</param>
/// <param name="IsActive">在籍中か（退団しても、過去の記録のために名簿から消さない）。</param>
public sealed record MasterPlayer(PlayerId PlayerId, Name Name, ShirtNumber ShirtNumber, Position Position, bool IsActive);

/// <summary>画面 S6 に出す、戦術タグ1つ。</summary>
/// <param name="TagId">タグ。</param>
/// <param name="Name">名前。</param>
/// <param name="Kind">良かった点か、悪かった点か。</param>
/// <param name="Keywords">AI の候補から選ぶときに使うキーワード（入れた順。作業指示書 D9）。</param>
/// <param name="IsActive">使用中か（過去のレビューに残るので、消さずに使用中でなくする）。</param>
public sealed record MasterTag(TagId TagId, Name Name, TagKind Kind, IReadOnlyList<string> Keywords, bool IsActive);

/// <summary>画面 S6（マスタ管理）。</summary>
/// <param name="Players">選手名簿の全員（在籍中でない選手も。背番号の順。同じ番号なら選手の ID の順）。</param>
/// <param name="Tags">戦術タグのすべて（使用中でないタグも。種類の順。同じ種類なら作った順＝タグの ID の順）。</param>
public sealed record MastersView(IReadOnlyList<MasterPlayer> Players, IReadOnlyList<MasterTag> Tags);

/// <summary>
/// 画面 S6（マスタ管理）に、選手名簿と戦術タグの一覧を出す（作業指示書 3-2d）。読むだけで、何も書き込まない。
/// 失敗しない（まだ何も登録していなければ、空の一覧を返す）。登録と変更は、同じ名前空間の <see cref="RegisterPlayer"/>、<see cref="ChangePlayer"/>、
/// <see cref="CreateTag"/>、<see cref="ChangeTag"/>（3-2e）。
/// </summary>
public sealed class GetMasters(IPlayerRepository players, ITagRepository tags)
{
    public async Task<MastersView> ExecuteAsync(CancellationToken cancellationToken)
    {
        var roster = await players.ListAsync(cancellationToken);
        var masterTags = await tags.ListAsync(cancellationToken);

        return new MastersView(
            [.. roster
                .OrderBy(p => p.ShirtNumber.Value)
                .ThenBy(p => p.Id.Value)
                .Select(p => new MasterPlayer(p.Id, p.Name, p.ShirtNumber, p.Position, p.IsActive))],
            [.. masterTags
                .OrderBy(t => t.Kind)
                .ThenBy(t => t.Id.Value)
                .Select(t => new MasterTag(t.Id, t.Name, t.Kind, [.. t.Keywords.Values], t.IsActive))]);
    }
}
