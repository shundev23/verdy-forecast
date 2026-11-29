using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Tags;

/// <summary>戦術タグの候補。</summary>
/// <param name="TagIds">候補のタグ（マスタにあって使用中のものだけ。ID の小さい順）。</param>
/// <param name="SuggesterAvailable">候補を出すサービスが使えたか。使えなかったときは候補なしで、画面では自分で選ぶ。</param>
public sealed record TagSuggestions(IReadOnlyList<TagId> TagIds, bool SuggesterAvailable);

/// <summary>
/// 試合後のメモから、戦術タグの候補を出す（作業指示書 3-2、D9）。AI が出した語句は信用しない入力として扱い、
/// マスタにある使用中のタグのうち、語句に名前かキーワードが含まれるものだけを候補にする（<see cref="Tag.IsSuggestedBy"/>。脅威モデルの T20）。
/// メモが空のときは、AI を呼ばない。AI が使えないときは、候補なしで続ける。メモはここでは保存しない（レビューの保存で保存する）。
/// </summary>
public sealed class SuggestTags(ITagSuggester suggester, ITagRepository tags)
{
    public async Task<TagSuggestions> ExecuteAsync(string? memo, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(memo))
        {
            return new TagSuggestions([], SuggesterAvailable: true);
        }

        var phrases = await suggester.SuggestAsync(memo, cancellationToken);
        if (phrases.IsFailure)
        {
            return new TagSuggestions([], SuggesterAvailable: false);
        }

        // 応答に null が混ざっていても、落とさずに飛ばす
        var masterTags = await tags.ListAsync(cancellationToken);
        var candidates = masterTags
            .Where(tag => phrases.Value.Any(phrase => phrase is not null && tag.IsSuggestedBy(phrase)))
            .OrderBy(tag => tag.Id.Value)
            .Select(tag => tag.Id)
            .ToList();
        return new TagSuggestions(candidates, SuggesterAvailable: true);
    }
}
