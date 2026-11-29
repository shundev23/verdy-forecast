using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Tags;

/// <summary>戦術タグのマスタに関する失敗。</summary>
public static class TagErrors
{
    public static readonly DomainError KeywordRequired = new("tag.keywordRequired", "キーワードを空にはできません。");

    public static readonly DomainError KeywordTooLong = new("tag.keywordTooLong", "キーワードは20文字以内にしてください。");

    public static readonly DomainError TooManyKeywords = new("tag.tooManyKeywords", "キーワードは、1つのタグに10個までにしてください。");
}
