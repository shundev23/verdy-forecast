using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Infrastructure.Persistence.Rows;

/// <summary>取得元の ID の列の長さ（長すぎる ID は SQL Server がエラーにする。4-3 で、形式の誤りとして先に外す）。</summary>
internal static class ExternalIdColumns
{
    public const int SourceMaxLength = 50;

    public const int ValueMaxLength = 100;
}

/// <summary>チームの、取得元での ID（TeamExternalIds）。取得元と値の組が主キー（大文字と小文字を区別する）。</summary>
internal sealed class TeamExternalIdRow
{
    public required string Source { get; init; }

    public required string Value { get; init; }

    public required TeamId TeamId { get; init; }
}

/// <summary>試合の、取得元での ID（MatchExternalIds）。取得元と値の組が主キー（大文字と小文字を区別する）。</summary>
internal sealed class MatchExternalIdRow
{
    public required string Source { get; init; }

    public required string Value { get; init; }

    public required MatchId MatchId { get; init; }
}
