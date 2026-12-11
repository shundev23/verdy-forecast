namespace VerdyForecast.Application.Ports;

/// <summary>取得元から受け取ったままのデータ（原本）。<see cref="IRawDataStore"/> で保存する。</summary>
/// <param name="Source">取得元の名前（例: j1-match-data）。</param>
/// <param name="FetchId">この取得の ID（取得元の実装が、取得ごとに重ならないように決める。原本の保存先の名前に使う）。</param>
/// <param name="FetchedAt">取得した日時（UTC）。</param>
/// <param name="ContentType">中身の形式（例: application/json）。</param>
/// <param name="Content">受け取ったままの中身。</param>
public sealed record RawDocument(string Source, string FetchId, DateTimeOffset FetchedAt, string ContentType, ReadOnlyMemory<byte> Content);
