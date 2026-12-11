using System.Globalization;
using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Matches;

/// <summary>
/// シーズン。春秋制の年は「2025」、秋春制のシーズンは「2026-27」の形（作業指示書の7章）。
/// 2026年前半の百年構想リーグは「2026」。
/// </summary>
public sealed record Season
{
    public const int FirstYear = 1993;
    public const int LastYear = 2099;

    /// <summary>秋春制に変わった年。この年の前半が百年構想リーグ（「2026」）で、7月から「2026-27」の形のシーズンになる。</summary>
    public const int SplitSeasonStartYear = 2026;

    // シーズンの期間は日本時間で区切る（Jリーグの日程は日本時間で決まる。日本に夏時間はない）
    private static readonly TimeSpan _japanOffset = TimeSpan.FromHours(9);

    private Season(string value) => Value = value;

    public string Value { get; }

    public static Result<Season> Create(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        return IsCalendarYear(text) || IsSplitYear(text)
            ? Result.Success(new Season(text))
            : Result.Failure<Season>(MatchErrors.InvalidSeason);
    }

    /// <summary>
    /// キックオフが、このシーズンの期間に入るか（取り込みで、日程の日時の誤りを見つけるため。作業指示書の「4-3 の方針で決めたこと」。脅威モデルの T15）。
    /// 期間は日本時間の0時で区切り、始まりを含み、終わりを含まない。続くシーズンの期間は重ならない。
    /// <list type="bullet">
    /// <item>「2025」までの年: 1月1日から、次の年の1月1日まで。</item>
    /// <item>「2026」（百年構想リーグ）: 2026年1月1日から、7月1日まで。</item>
    /// <item>「2026-27」からの形: 7月1日から、次の年の7月1日まで。</item>
    /// <item>J1 にない形（2027年からの年だけの形と、2025年までの「2024-25」の形）: 期間がないので、どのキックオフも入らない。</item>
    /// </list>
    /// </summary>
    public bool Contains(KickoffTime kickoff)
    {
        ArgumentNullException.ThrowIfNull(kickoff);
        return Period() is { } period && period.Start <= kickoff.Utc && kickoff.Utc < period.End;
    }

    public override string ToString() => Value;

    // 期間の始まりと終わり（日本時間の0時）。J1 にない形なら null
    private (DateTimeOffset Start, DateTimeOffset End)? Period()
    {
        var year = int.Parse(Value.AsSpan(0, 4), CultureInfo.InvariantCulture);
        var split = Value.Length == 7;
        return (split, year) switch
        {
            (false, < SplitSeasonStartYear) => (JapanMidnight(year, 1), JapanMidnight(year + 1, 1)),
            (false, SplitSeasonStartYear) => (JapanMidnight(year, 1), JapanMidnight(year, 7)),
            (true, >= SplitSeasonStartYear) => (JapanMidnight(year, 7), JapanMidnight(year + 1, 7)),
            _ => null,
        };
    }

    private static DateTimeOffset JapanMidnight(int year, int month) => new(year, month, 1, 0, 0, 0, _japanOffset);

    // 「2025」の形
    private static bool IsCalendarYear(string text) =>
        text.Length == 4 && TryParseYear(text.AsSpan(0, 4), out _);

    // 「2026-27」の形。後ろの2桁は、前の年の次の年
    private static bool IsSplitYear(string text) =>
        text.Length == 7
        && text[4] == '-'
        && TryParseYear(text.AsSpan(0, 4), out var startYear)
        && TryParseDigits(text.AsSpan(5, 2), out var nextYear)
        && nextYear == (startYear + 1) % 100;

    private static bool TryParseYear(ReadOnlySpan<char> digits, out int year) =>
        TryParseDigits(digits, out year) && year is >= FirstYear and <= LastYear;

    private static bool TryParseDigits(ReadOnlySpan<char> digits, out int number)
    {
        number = 0;
        foreach (var c in digits)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }

            number = (number * 10) + (c - '0');
        }

        return true;
    }
}
