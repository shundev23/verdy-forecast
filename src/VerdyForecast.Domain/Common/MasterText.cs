using System.Globalization;
using System.Text;

namespace VerdyForecast.Domain.Common;

/// <summary>
/// 画面 S6（選手名簿と戦術タグ）で入れる名前とキーワードの、文字の決まり（作業指示書 3-3）。
/// 見た目が同じで違う名前ができないように、見えない文字と壊れた文字を断る。断るのは、制御文字（Unicode の Cc）、書式文字（Cf）、
/// 行と段落の区切り（Zl、Zp）、Unicode の非文字（U+FFFE、U+FDD0 など）、置き換え文字（U+FFFD）と、対になっていないサロゲート。
/// 取り込んだチーム名にも使う <see cref="Name"/> には入れない（取得元の名前の文字で、試合を取り込めなくならないように。作業指示書 3-2e）。
/// 異体字セレクタや結合用の記号（Unicode の Mn）、ハングルの埋め字（Lo）、割り当てのない文字（Cn。U+2065 など、画面に出ないものもある）、
/// 形の似た別の文字などの紛らわしさは、ここでは見ない（名前を入れるのは自分だけなので、受け入れる。作業指示書 3-3）。
/// </summary>
public static class MasterText
{
    /// <summary>
    /// 選手やタグの名前を作る。<see cref="Name.Create"/> の決まり（前後の空白を除いて1〜50文字）に、使えない文字の決まりを足したもの。
    /// 文字は、前後の空白を除いたあと（保存する値）で確かめる。
    /// </summary>
    public static Result<Name> CreateName(string? value)
    {
        var name = Name.Create(value);
        if (name.IsFailure)
        {
            return name;
        }

        return HasForbiddenCharacter(name.Value.Value) ? Result.Failure<Name>(CommonErrors.NameInvalidCharacter) : name;
    }

    /// <summary>名前やキーワードに使えない文字が入っているか。</summary>
    public static bool HasForbiddenCharacter(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        // char ごとではなく、Rune（コードポイント）ごとに見る（U+E0041 などの、BMP の外の書式文字を、サロゲートとして見逃さないように）。
        // 対になっていないサロゲートは、EnumerateRunes が置き換え文字にして返すので、置き換え文字と一緒に断る
        foreach (var rune in value.EnumerateRunes())
        {
            if (rune == Rune.ReplacementChar || IsNoncharacter(rune.Value))
            {
                return true;
            }

            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
                or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Unicode の非文字か（U+FDD0〜U+FDEF と、各面の最後の2つ。U+FFFE、U+FFFF、U+1FFFE、…、U+10FFFF）。
    /// 文字に使わないと決まっている値で、.NET の正規化が例外を出すことがある（Tags の TagText でも使う）。
    /// </summary>
    internal static bool IsNoncharacter(int codePoint) =>
        codePoint is >= 0xFDD0 and <= 0xFDEF || (codePoint & 0xFFFE) == 0xFFFE;
}
