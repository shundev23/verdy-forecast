using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Tags;

/// <summary>
/// 戦術タグのキーワード（作業指示書 D9）。AI が出した候補の語句に、タグの名前かキーワードが含まれていれば、そのタグを候補にする。
/// 1つは前後の空白を除いて1〜20文字で、1つのタグに10個まで（入れた数で数え、同じものも数える。0個でもよい。そのときは名前だけで比べる）。
/// 見えない文字と壊れた文字は使えない（<see cref="MasterText"/>。作業指示書 3-3）。
/// 同じキーワード（全角と半角、大文字と小文字の違いだけのものも含む）は、最初の1つにまとめる。
/// </summary>
public sealed class TagKeywords
{
    public const int MaxLength = 20;
    public const int MaxCount = 10;

    private readonly string[] _values;

    private TagKeywords(string[] values) => _values = values;

    /// <summary>キーワードなし。</summary>
    public static TagKeywords None { get; } = new([]);

    /// <summary>キーワード（入れた順。前後の空白は除いてある）。</summary>
    public IReadOnlyList<string> Values => _values;

    /// <summary>
    /// 同じキーワードを、同じ順で持っているか（1文字も違わないとき。全角と半角、大文字と小文字の違いも、違いとみなす）。
    /// マスタの変更で「今と同じ」かを決めるのに使う（書き方や順番の直しも、変更として保存するため）。
    /// </summary>
    public bool SameAs(TagKeywords other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return _values.SequenceEqual(other._values, StringComparer.Ordinal);
    }

    public static Result<TagKeywords> Create(IReadOnlyCollection<string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        // 入れた数で数える（画面で入れられる数と同じ決まりにするため。作業指示書 3-3）。
        // 同じものをまとめる比べ方は、数の2乗だけかかるので、1つずつ確かめる前に断る
        if (values.Count > MaxCount)
        {
            return Result.Failure<TagKeywords>(TagErrors.TooManyKeywords);
        }

        var keywords = new List<string>();
        foreach (var value in values)
        {
            var trimmed = value?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                return Result.Failure<TagKeywords>(TagErrors.KeywordRequired);
            }

            if (trimmed.Length > MaxLength)
            {
                return Result.Failure<TagKeywords>(TagErrors.KeywordTooLong);
            }

            // 入れた値を、まとめる前に1つずつ確かめる（まとめて消える値も、同じ決まりで断る）
            if (MasterText.HasForbiddenCharacter(trimmed))
            {
                return Result.Failure<TagKeywords>(TagErrors.KeywordInvalidCharacter);
            }

            if (!keywords.Exists(keyword => TagText.AreSame(keyword, trimmed)))
            {
                keywords.Add(trimmed);
            }
        }

        return Result.Success(new TagKeywords([.. keywords]));
    }
}
