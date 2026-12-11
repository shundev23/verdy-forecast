namespace VerdyForecast.Application.Common;

/// <summary>
/// 試合結果の取得元の設定（秘密情報ではない）。取得元は1つだけ（作業指示書 3-2c。取得元を差し替えるときに、取り込み済みのチームと試合の結びつけを作る）。
/// 名前は、取得を試した記録（<see cref="Ports.FetchAttempt"/>）に使い、受け取った原本と、取得元での ID の取得元が、この名前と同じかを確かめる。
/// ヴェルディの取得元での ID（<see cref="VerdyTeamSettings"/>）の取得元も、この名前にする。
/// </summary>
/// <param name="Name">取得元の名前（例: j1-match-data）。</param>
public sealed record MatchResultSourceSettings(string Name);
