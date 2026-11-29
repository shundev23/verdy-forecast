using System.Text;

namespace VerdyForecast.Domain.Tags;

/// <summary>
/// タグの名前やキーワードと、AI が出した語句を比べるときの、文字のそろえ方（作業指示書 D9）。
/// 全角と半角（「ＣＫ」と「CK」、「ｺｰﾅｰ」と「コーナー」）の違いは NFKC でそろえ、大文字と小文字の違いは無視する。
/// </summary>
internal static class TagText
{
    private const char ReplacementCharacter = (char)0xFFFD;

    /// <summary>
    /// NFKC でそろえる。AI の応答などに、正規化できない文字（対になっていないサロゲートと、U+FFFE などの Unicode の非文字）が入っていても
    /// 落とさないよう、その文字は置き換え文字（U+FFFD）にしてから正規化する（脅威モデルの T20）。
    /// .NET の Normalize は、ICU では対になっていないサロゲートと U+FFFE で、NLS ではほかの非文字でも例外を出すので、非文字はすべて置き換える。
    /// </summary>
    public static string Normalize(string value) => ReplaceUnnormalizable(value).Normalize(NormalizationForm.FormKC);

    public static bool AreSame(string a, string b) => string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// そろえた語句（<see cref="Normalize"/> の結果）に、その言葉が含まれているか。
    /// 置き換え文字を含む言葉（正規化できない文字が入った名前やキーワード）は、どの語句とも一致させない
    /// （置き換えた文字どうしが一致して、壊れた語句を何でも拾わないように）。
    /// </summary>
    public static bool Contains(string normalizedPhrase, string word)
    {
        var normalizedWord = Normalize(word);
        return !normalizedWord.Contains(ReplacementCharacter, StringComparison.Ordinal)
            && normalizedPhrase.Contains(normalizedWord, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReplaceUnnormalizable(string value)
    {
        var builder = new StringBuilder(value.Length);

        // 対になっていないサロゲートは、EnumerateRunes が置き換え文字にして返す
        foreach (var rune in value.EnumerateRunes())
        {
            builder.Append((IsNoncharacter(rune.Value) ? Rune.ReplacementChar : rune).ToString());
        }

        return builder.ToString();
    }

    // Unicode の非文字（U+FDD0〜U+FDEF と、各面の最後の2つ。U+FFFE、U+FFFF、U+1FFFE、…、U+10FFFF）
    private static bool IsNoncharacter(int codePoint) =>
        codePoint is >= 0xFDD0 and <= 0xFDEF || (codePoint & 0xFFFE) == 0xFFFE;
}
