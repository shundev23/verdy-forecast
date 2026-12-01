using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Tags;

/// <summary>戦術タグのマスタに関する失敗。</summary>
public static class TagErrors
{
    public static readonly DomainError KeywordRequired = new("tag.keywordRequired", "キーワードを空にはできません。");

    public static readonly DomainError KeywordTooLong = new("tag.keywordTooLong", "キーワードは20文字以内にしてください。");

    public static readonly DomainError TooManyKeywords = new("tag.tooManyKeywords", "キーワードは、1つのタグに10個までにしてください。");

    /// <summary>同じ種類に、同じ名前のタグがある（<see cref="TagNameRule"/>）。今のマスタの状態によるので、API では 409 にする。</summary>
    public static readonly DomainError NameTaken =
        new("tag.nameTaken", "同じ種類に、同じ名前の戦術タグがあります（使用中でないタグも含みます。全角と半角、大文字と小文字の違いは、同じ名前とみなします）。そのタグを使用中に戻すか、先にそのタグの名前を変えてください。");
}
