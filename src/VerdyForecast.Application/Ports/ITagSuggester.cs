using VerdyForecast.Domain.Common;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// 試合後のメモから、戦術タグの候補を出す（実装は Azure AI Language）。AI Language は文章だけを受け取るので、スタッツは渡さない（3-2 で決定）。
/// 送り先は許可リストのものだけで、タイムアウトとリトライは実装が受け持つ。メモの本文はログに出さない。
/// </summary>
public interface ITagSuggester
{
    /// <summary>
    /// 候補になる語句を返す。マスタのタグとは限らないので、マスタにあるタグだけを候補にするのは呼ぶ側（ユースケース。脅威モデルの T20）。
    /// サービスが使えないときは失敗の結果を返す（<see cref="PortErrors.TagSuggesterUnavailable"/>）。呼ぶ側は、候補なしで続ける。
    /// </summary>
    Task<Result<IReadOnlyList<string>>> SuggestAsync(string memo, CancellationToken cancellationToken);
}
