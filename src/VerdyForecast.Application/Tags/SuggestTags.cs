using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Tags;

/// <summary>戦術タグの候補。</summary>
/// <param name="TagIds">候補のタグ（マスタにあって使用中のものだけ。ID の小さい順）。</param>
/// <param name="SuggesterAvailable">候補を出すサービスが使えたか。使えなかったときは候補なしで、画面では自分で選ぶ。</param>
public sealed record TagSuggestions(IReadOnlyList<TagId> TagIds, bool SuggesterAvailable);

/// <summary>
/// 試合後のメモから、戦術タグの候補を出す（作業指示書 3-2、D9）。AI が出した語句は信用しない入力として扱い、
/// マスタにある使用中のタグのうち、語句に名前かキーワードが含まれるものだけを候補にする（<see cref="Tag.IsSuggestedBy"/>。脅威モデルの T20）。
/// メモは、レビューの保存と同じ決まりで確かめ（<see cref="ReviewMemo"/>。2,000文字まで。作業指示書 D10）、長すぎるときは AI を呼ばずに失敗を返す
/// （AI Language の1つの文書の上限より長いものを送らないように）。メモが空のときは、AI を呼ばない。AI が使えないときは、候補なしで続ける。
/// メモはここでは保存しない（レビューの保存で保存する）。
/// </summary>
public sealed class SuggestTags(ITagSuggester suggester, ITagRepository tags)
{
    public async Task<Result<TagSuggestions>> ExecuteAsync(string? memo, CancellationToken cancellationToken)
    {
        var checkedMemo = ReviewMemo.Create(memo);
        if (checkedMemo.IsFailure)
        {
            return Result.Failure<TagSuggestions>(checkedMemo.Error);
        }

        var text = checkedMemo.Value.Value;
        if (string.IsNullOrWhiteSpace(text))
        {
            return Result.Success(new TagSuggestions([], SuggesterAvailable: true));
        }

        var phrases = await suggester.SuggestAsync(text, cancellationToken);
        if (phrases.IsFailure)
        {
            return Result.Success(new TagSuggestions([], SuggesterAvailable: false));
        }

        // 応答に null が混ざっていても、落とさずに飛ばす
        var masterTags = await tags.ListAsync(cancellationToken);
        var candidates = masterTags
            .Where(tag => phrases.Value.Any(phrase => phrase is not null && tag.IsSuggestedBy(phrase)))
            .OrderBy(tag => tag.Id.Value)
            .Select(tag => tag.Id)
            .ToList();
        return Result.Success(new TagSuggestions(candidates, SuggesterAvailable: true));
    }
}
