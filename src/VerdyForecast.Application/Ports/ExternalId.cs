namespace VerdyForecast.Application.Ports;

/// <summary>
/// 取得元（API-Football など）での ID。取り込んだ試合やチームを、次に取り込むときに見つけるために、取得元の名前と一緒に持つ。
/// 1つの試合やチームが、取得元ごとに別の ID を持てる（取得元を差し替えたとき）。比べるときは、大文字と小文字を区別する。
/// </summary>
/// <param name="Source">取得元の名前（例: api-football）。</param>
/// <param name="Value">取得元での ID。</param>
public sealed record ExternalId(string Source, string Value);
