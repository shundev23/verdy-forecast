using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Ports;

/// <summary>取得元での試合の状態。取得元の表し方は、実装（Infrastructure）でこの6つに直す（振り分け方は、試合データ API の契約 <c>docs/match-data-api.md</c> の5章）。</summary>
public enum ExternalMatchStatus
{
    /// <summary>予定（まだ始まっていない）</summary>
    Scheduled,

    /// <summary>試合中（取り込みでは、結果として使わない。数分で再開する一時的な中断も、ここに入れる）</summary>
    InProgress,

    /// <summary>延期・中止（始まっていない、日時を決め直す試合。日時が決まっていなければ、キックオフは null）</summary>
    Postponed,

    /// <summary>
    /// 中断（始まってから止まり、別の日に続きをする試合。日時が決まっていなければ、キックオフは null）。
    /// 予想はロックしたままにして、答え合わせもしない（作業指示書 3-2c）。延期と見分けられない取得元では、延期にする。
    /// </summary>
    Suspended,

    /// <summary>終わった（90分のスコアが決まった）</summary>
    Finished,

    /// <summary>上のどれにも当てはまらない状態（没収試合など。取り込まずに、ログに残す）</summary>
    Other,
}

/// <summary>取得元でのチーム。</summary>
public sealed record ExternalTeam(ExternalId Id, string Name);

/// <summary>
/// 取得元から受け取った試合1つ。取得元の ID と値のままで、Domain の型に直すのは取り込むユースケース
/// （そのときに値オブジェクトの作成で、もう一度確かめる）。
/// </summary>
/// <param name="Id">取得元での試合の ID。</param>
/// <param name="Season">シーズン（「2025」や「2026-27」の形。取得元の表し方から、実装でこの形に直しておく）。</param>
/// <param name="Kickoff">キックオフの日時（UTC）。決まっていなければ null。</param>
/// <param name="Home">ホームのチーム。</param>
/// <param name="Away">アウェイのチーム。</param>
/// <param name="Status">試合の状態。</param>
/// <param name="HomeGoals">ホームの90分の得点（PK 戦の結果は含めない）。終わっていなければ null。</param>
/// <param name="AwayGoals">アウェイの90分の得点。終わっていなければ null。</param>
public sealed record ExternalMatch(
    ExternalId Id,
    string Season,
    DateTimeOffset? Kickoff,
    ExternalTeam Home,
    ExternalTeam Away,
    ExternalMatchStatus Status,
    int? HomeGoals,
    int? AwayGoals);

/// <summary>受け取ったままのデータの形式を確かめて、試合に直した結果。</summary>
/// <param name="Matches">形式の確かめに通った試合。</param>
/// <param name="RejectedItems">形式がおかしくて外した項目の説明（ログに残す。取り込まない。個人のデータは入らない）。</param>
public sealed record ParsedMatchResults(IReadOnlyList<ExternalMatch> Matches, IReadOnlyList<string> RejectedItems);

/// <summary>
/// 全チームの試合の日程と結果の取得（実装は、自分の試合データ API（サブプロジェクト j1-match-data）のクライアント。契約は <c>docs/match-data-api.md</c>。作業指示書 4-3b）。
/// 取り込みは「受け取る → 原本を保存する（<see cref="IRawDataStore"/>）→ 形式を確かめる → 取り込む」の順にするため、
/// 受け取ることと、形式を確かめることを分けている（形式がおかしいデータの原本も残すため）。
/// 通信するホストは許可リストのものだけで、タイムアウトとリトライ、1日の回数の上限は実装が受け持つ。
/// </summary>
public interface IMatchResultSource
{
    /// <summary>
    /// 指定したシーズンの全試合を、受け取ったままのデータで返す。取得元につながらない、1日の回数の上限に達した、などの想定した失敗は、
    /// 例外ではなく失敗の結果で返す（<see cref="PortErrors"/>）。呼ぶ側は、前回までのデータで動き続ける。
    /// </summary>
    Task<Result<RawDocument>> FetchSeasonAsync(Season season, CancellationToken cancellationToken);

    /// <summary>
    /// 受け取ったままのデータの形式を確かめて、試合に直す。全体の形式がおかしいときは、失敗の結果で返す（<see cref="PortErrors.SourceInvalidResponse"/>）。
    /// 項目ごとにおかしいものは外して、<see cref="ParsedMatchResults.RejectedItems"/> に入れる。保存した原本を、あとで読み直すときにも使える。
    /// </summary>
    Task<Result<ParsedMatchResults>> ParseAsync(RawDocument document, CancellationToken cancellationToken);
}
