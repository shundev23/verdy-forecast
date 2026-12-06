using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Infrastructure.Persistence.Conversions;

// Domain の値オブジェクトと、DB の列の値の変換。名前、シーズン、背番号、キーワード、採点は、読み戻すときも Domain の作り方を通すので、
// 決まりに合わない値が DB にあれば例外になる（黙って直したり、別の値にしたりしない）。ほかの値（ID、キックオフ、複合型のスコアなど）は、
// 書き込みが Domain を通る前提で、そのまま読む（作業指示書の「4-1 の方針で決めたこと」）

/// <summary>チームの ID（int）。</summary>
internal sealed class TeamIdConverter() : ValueConverter<TeamId, int>(id => id.Value, value => new TeamId(value));

/// <summary>試合の ID（int）。</summary>
internal sealed class MatchIdConverter() : ValueConverter<MatchId, int>(id => id.Value, value => new MatchId(value));

/// <summary>名前（nvarchar(50)）。</summary>
internal sealed class NameConverter() : ValueConverter<Name, string>(name => name.Value, value => Name.Create(value).Value);

/// <summary>シーズン（「2025」や「2026-27」）。</summary>
internal sealed class SeasonConverter() : ValueConverter<Season, string>(season => season.Value, value => Season.Create(value).Value)
{
    /// <summary>列の長さ（「2026-27」の7文字）。</summary>
    public const int MaxLength = 7;
}

/// <summary>キックオフの日時（UTC の datetimeoffset）。</summary>
internal sealed class KickoffTimeConverter() : ValueConverter<KickoffTime, DateTimeOffset>(kickoff => kickoff.Utc, value => KickoffTime.From(value));

/// <summary>選手の ID（int）。</summary>
internal sealed class PlayerIdConverter() : ValueConverter<PlayerId, int>(id => id.Value, value => new PlayerId(value));

/// <summary>戦術タグの ID（int）。</summary>
internal sealed class TagIdConverter() : ValueConverter<TagId, int>(id => id.Value, value => new TagId(value));

/// <summary>背番号（int）。</summary>
internal sealed class ShirtNumberConverter() : ValueConverter<ShirtNumber, int>(number => number.Value, value => ShirtNumber.Create(value).Value);

/// <summary>
/// 採点（decimal(3,1)。1.0〜10.0 の 0.5 刻みなので、小数第1位までで同じ値に戻る）。参考点と最終点の列（PlayerRatings）に使う。
/// </summary>
internal sealed class RatingScoreConverter() : ValueConverter<RatingScore, decimal>(score => score.Value, value => RatingScore.Create(value).Value)
{
    /// <summary>列の桁数（10.0 の3桁）。</summary>
    public const int Precision = 3;

    /// <summary>列の小数の桁数。</summary>
    public const int Scale = 1;
}

/// <summary>
/// 戦術タグのキーワード（改行で区切った1列。作業指示書の「4-1b の方針で決めたこと」）。改行は、キーワードに使えない文字（MasterText の制御文字）
/// なので、キーワードの中に現れない。キーワードなしは空の文字列。1つ20文字は Domain で守り、列は全部が入る長さにする。
/// </summary>
internal sealed class TagKeywordsConverter() : ValueConverter<TagKeywords, string>(keywords => ToColumn(keywords), value => FromColumn(value))
{
    /// <summary>キーワードの区切り（改行。U+000A）。</summary>
    public const char Separator = '\n';

    /// <summary>列の長さ（20文字 × 10個 + 区切り9つ = 209。文字は UTF-16 の単位で数え、Domain の数え方と同じ）。</summary>
    public const int MaxLength = (TagKeywords.MaxLength * TagKeywords.MaxCount) + (TagKeywords.MaxCount - 1);

    public static string ToColumn(TagKeywords keywords)
    {
        ArgumentNullException.ThrowIfNull(keywords);
        return string.Join(Separator, keywords.Values);
    }

    public static TagKeywords FromColumn(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return TagKeywords.Create(value.Length == 0 ? [] : value.Split(Separator)).Value;
    }
}

/// <summary>
/// キーワードの比べ方（<see cref="TagKeywords.SameAs"/>。順番と、1文字の違いも区別する）。同じキーワードを入れ直しただけなら、変更として保存しない。
/// TagKeywords は中身の変わらない型なので、写しは同じインスタンスでよい。
/// </summary>
internal sealed class TagKeywordsComparer() : ValueComparer<TagKeywords>(
    (left, right) => AreSame(left, right),
    keywords => StringComparer.Ordinal.GetHashCode(TagKeywordsConverter.ToColumn(keywords)),
    keywords => keywords)
{
    public static bool AreSame(TagKeywords? left, TagKeywords? right) =>
        ReferenceEquals(left, right) || (left is not null && right is not null && left.SameAs(right));
}
