namespace VerdyForecast.Infrastructure.Persistence.Rows;

/// <summary>取得データの原本の記録（RawDataRecords）。足すだけで、変えない。原本そのものは Blob の raw コンテナにある（作業指示書 4-2a）。</summary>
internal sealed class RawDataRecordRow
{
    /// <summary>足した順の番号。</summary>
    public int Id { get; init; }

    /// <summary>取得元の名前。</summary>
    public required string Source { get; init; }

    /// <summary>原本の場所（raw/{取得元}/{yyyy}/{MM}/{dd}/{取得の ID}.json。一意。大文字と小文字を区別する）。</summary>
    public required string Location { get; init; }

    /// <summary>原本の中身の SHA-256（小文字の16進数の64文字）。</summary>
    public required string Sha256 { get; init; }

    /// <summary>原本の中身の大きさ（バイト）。</summary>
    public required long Length { get; init; }

    /// <summary>取得元が返した中身の形式（例: application/json）。</summary>
    public required string ContentType { get; init; }

    /// <summary>取得した日時（UTC。100ns の細かさで保存する）。</summary>
    public required DateTimeOffset FetchedAt { get; init; }
}
