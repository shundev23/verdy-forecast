namespace VerdyForecast.Infrastructure.Persistence.Rows;

/// <summary>試合結果の取得を試した記録（FetchLogs）。足すだけで、変えない。</summary>
internal sealed class FetchLogRow
{
    /// <summary>足した順の番号（試した日時が同じ記録の、どちらが新しいかを決める）。</summary>
    public int Id { get; init; }

    public required string Source { get; init; }

    /// <summary>試した日時（UTC。秒で切らずに、100ns の細かさで保存する。作業指示書 3-2c-2）。</summary>
    public required DateTimeOffset AttemptedAt { get; init; }

    /// <summary>失敗したときのエラーの Code。取れたときは null。</summary>
    public string? ErrorCode { get; init; }
}
