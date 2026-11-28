using VerdyForecast.Domain.Common;

namespace VerdyForecast.Application.Ports;

/// <summary>ポートが返す、想定した失敗（外部のサービスにつながらないなど）。Code の形は Domain のエラーとそろえ、層をまたいでも重ねない。</summary>
public static class PortErrors
{
    public static readonly DomainError SourceUnavailable = new("source.unavailable", "試合結果の取得元につながりません。");

    public static readonly DomainError SourceQuotaExceeded = new("source.quotaExceeded", "試合結果の取得元の、1日の回数の上限に達しました。");

    public static readonly DomainError SourceInvalidResponse = new("source.invalidResponse", "試合結果の取得元から受け取ったデータの形式が正しくありません。");

    public static readonly DomainError TagSuggesterUnavailable = new("tag.suggesterUnavailable", "戦術タグの候補を出すサービスが使えません。");
}
