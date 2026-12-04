using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Infrastructure.Persistence.Conversions;

// Domain の値オブジェクトと、DB の列の値の変換。名前とシーズンは、読み戻すときも Domain の作り方を通すので、決まりに合わない値が DB にあれば
// 例外になる（黙って直したり、別の値にしたりしない）。ほかの値（ID、キックオフ、複合型のスコアなど）は、書き込みが Domain を通る前提で、
// そのまま読む（作業指示書の「4-1 の方針で決めたこと」）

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
