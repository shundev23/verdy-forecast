namespace VerdyForecast.Infrastructure.Persistence.Rows;

/// <summary>
/// 学習用のスナップショットの、1つのファイルの記録（SnapshotRecords）。足すだけで、変えない。ファイルそのものは Blob の snapshots コンテナにある
/// （作業指示書 4-2b）。1回の書き出しは、同じ書き出しの名前の、表の数の行になる。
/// </summary>
internal sealed class SnapshotRecordRow
{
    /// <summary>足した順の番号。</summary>
    public int Id { get; init; }

    /// <summary>書き出しの名前（書き出した日時の UTC を yyyyMMddTHHmmssfffZ の形にしたもの）。</summary>
    public required string Name { get; init; }

    /// <summary>ファイルの場所（snapshots/{書き出しの名前}/{表の名前}.csv。一意。大文字と小文字を区別する）。</summary>
    public required string Location { get; init; }

    /// <summary>ファイルの中身の SHA-256（小文字の16進数の64文字）。</summary>
    public required string Sha256 { get; init; }

    /// <summary>ファイルの中身の大きさ（バイト）。</summary>
    public required long Length { get; init; }

    /// <summary>見出しを除いた行の数。</summary>
    public required int Rows { get; init; }

    /// <summary>書き出した日時（UTC。100ns の細かさで保存する）。</summary>
    public required DateTimeOffset CreatedAt { get; init; }
}
