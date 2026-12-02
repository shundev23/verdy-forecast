using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Reviews;

/// <summary>
/// 試合後のレビューのメモ（作業指示書 D10）。2,000文字まで。文字数は UTF-16 の単位で数える（画面の文字数や、DB の nvarchar と同じ数え方。
/// 絵文字など、BMP の外の文字は2文字と数える）。空でもよい。前後の空白も、書いたとおりに残す。文字の種類は確かめない（作業指示書 3-3）。
/// タグの候補を出すときは、AI Language に1つの文書として送る（2,000文字は、1つの文書の上限の5,120文字より短い）。
/// 本文は私的な内容なので、record にしない（ToString が本文を返さず、ログに出ないように。脅威モデルの T26）。
/// </summary>
public sealed class ReviewMemo
{
    public const int MaxLength = 2000;

    private ReviewMemo(string value) => Value = value;

    /// <summary>メモの本文。メモがなければ空。</summary>
    public string Value { get; }

    /// <summary>メモを作る。null は空のメモにする。</summary>
    public static Result<ReviewMemo> Create(string? value)
    {
        var text = value ?? string.Empty;
        return text.Length > MaxLength
            ? Result.Failure<ReviewMemo>(ReviewErrors.MemoTooLong)
            : Result.Success(new ReviewMemo(text));
    }
}
