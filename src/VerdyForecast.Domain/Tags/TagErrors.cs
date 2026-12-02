using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Tags;

/// <summary>戦術タグのマスタに関する失敗。</summary>
public static class TagErrors
{
    public static readonly DomainError KeywordRequired = new("tag.keywordRequired", "キーワードを空にはできません。");

    public static readonly DomainError KeywordTooLong = new("tag.keywordTooLong", "キーワードは20文字以内にしてください。");

    public static readonly DomainError TooManyKeywords = new("tag.tooManyKeywords", "キーワードは、1つのタグに10個までにしてください（同じものも数えます）。");

    /// <summary>キーワードに、使えない文字が入っている（<see cref="MasterText"/>。作業指示書 3-3）。</summary>
    public static readonly DomainError KeywordInvalidCharacter =
        new("tag.keywordInvalidCharacter", "キーワードに、見えない文字（制御文字や書式文字など）や壊れた文字は使えません。");

    /// <summary>同じ種類に、同じ名前のタグがある（<see cref="TagNameRule"/>）。今のマスタの状態によるので、API では 409 にする。</summary>
    public static readonly DomainError NameTaken =
        new("tag.nameTaken", "同じ種類に、同じ名前の戦術タグがあります（使用中でないタグも含みます。全角と半角、大文字と小文字の違いは、同じ名前とみなします）。そのタグを使用中に戻すか、先にそのタグの名前を変えてください。");
}
