using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// 学習用のスナップショット（作業指示書 4-2b）。入れるのは終わった試合のものだけ（脅威モデルの T11。終わっていない試合のモデルの予想を、
/// 自分の予想の前に見られないように）。メモの本文は入れない（型に持たない）。どの一覧も、試合のキックオフの順（同じ日時なら試合の ID の順）。
/// </summary>
/// <param name="CreatedAt">書き出した日時（UTC）。</param>
/// <param name="Matches">終わった試合（全チーム）。</param>
/// <param name="Forecasts">終わったヴェルディの試合の、答え合わせに使うモデルの予想（<see cref="Forecast.LatestBefore"/>。なければ行がない）。</param>
/// <param name="MyPredictions">終わったヴェルディの試合の、自分の予想（試合ごとに、見る前と最後の順。答え合わせと同じく、今のキックオフより前の版だけ）。</param>
/// <param name="Evaluations">終わったヴェルディの試合の、答え合わせの結果（試合ごとに、対象の順）。</param>
/// <param name="PlayerReviews">終わったヴェルディの試合の、選手ごとの出場の記録と採点（試合ごとに、選手の ID の順）。</param>
/// <param name="ReviewTags">終わったヴェルディの試合に付けた戦術タグ（試合ごとに、タグの ID の順）。</param>
/// <param name="TeamStats">終わったヴェルディの試合のスタッツ（試合ごとに、ヴェルディ、相手の順）。</param>
public sealed record Snapshot(
    DateTimeOffset CreatedAt,
    IReadOnlyList<SnapshotMatch> Matches,
    IReadOnlyList<SnapshotForecast> Forecasts,
    IReadOnlyList<SnapshotMyPrediction> MyPredictions,
    IReadOnlyList<MatchEvaluation> Evaluations,
    IReadOnlyList<SnapshotPlayerReview> PlayerReviews,
    IReadOnlyList<SnapshotReviewTag> ReviewTags,
    IReadOnlyList<SnapshotTeamStats> TeamStats);

/// <summary>終わった試合1つ（スコアは 90 分の、ホームから見た向き）。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="Season">シーズン。</param>
/// <param name="Kickoff">キックオフの日時（UTC）。</param>
/// <param name="HomeTeamId">ホームのチーム。</param>
/// <param name="HomeTeamName">ホームのチームの名前（書き出したときの値）。</param>
/// <param name="AwayTeamId">アウェイのチーム。</param>
/// <param name="AwayTeamName">アウェイのチームの名前（書き出したときの値）。</param>
/// <param name="Score">90分のスコア。</param>
/// <param name="WasSuspended">始まってから中断した試合か（答え合わせはしない。作業指示書 3-2c）。</param>
/// <param name="VerdySide">ヴェルディが、ホームとアウェイのどちらか。ヴェルディの試合でなければ null。</param>
public sealed record SnapshotMatch(
    MatchId MatchId,
    Season Season,
    DateTimeOffset Kickoff,
    TeamId HomeTeamId,
    Name HomeTeamName,
    TeamId AwayTeamId,
    Name AwayTeamName,
    Score Score,
    bool WasSuspended,
    Side? VerdySide);

/// <summary>終わったヴェルディの試合の、答え合わせに使うモデルの予想。</summary>
/// <param name="Forecast">予想（作った日時が今のキックオフより前の、いちばん新しいもの）。</param>
/// <param name="IsBurnIn">Elo の慣らしのシーズンの予想か（答え合わせでは、モデルの行を作らない。作業指示書 D4）。</param>
public sealed record SnapshotForecast(Forecast Forecast, bool IsBurnIn);

/// <summary>終わったヴェルディの試合の、自分の予想の1つの版（3択と予想スコアは、ヴェルディから見た向き）。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="Version">どの版か（見る前は、見せたときの写し。見せていなければ、最後の予想と同じ値。答え合わせと同じ選び方）。</param>
/// <param name="Choice">3択。</param>
/// <param name="PredictedScore">予想スコア。</param>
/// <param name="Percentages">自分が入れた％。入れていなければ null。</param>
/// <param name="EvaluationPercentages">評価に使う確率。</param>
/// <param name="EvaluationSource">評価に使う確率の出どころ。</param>
/// <param name="UpdatedAt">その版の、最後に変えた日時（UTC）。</param>
/// <param name="EnteredAt">最初に入れた日時（UTC）。</param>
/// <param name="ModelRevealedAt">モデルの予想を初めて見せた日時（UTC）。見せていなければ null。</param>
public sealed record SnapshotMyPrediction(
    MatchId MatchId,
    MyPredictionVersion Version,
    TeamOutcome Choice,
    TeamScore PredictedScore,
    OutcomePercentages? Percentages,
    OutcomePercentages EvaluationPercentages,
    EvaluationPercentagesSource EvaluationSource,
    DateTimeOffset UpdatedAt,
    DateTimeOffset EnteredAt,
    DateTimeOffset? ModelRevealedAt);

/// <summary>終わったヴェルディの試合の、選手1人の出場の記録と採点。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="PlayerId">選手。</param>
/// <param name="PlayerName">選手の名前（名簿の、書き出したときの値）。</param>
/// <param name="Position">ポジション（名簿の、書き出したときの値）。</param>
/// <param name="Appearance">出場の記録。</param>
/// <param name="Rating">採点（参考点と最終点）。なければ null。</param>
/// <param name="Mvp">その選手が MVP なら、その選び方。MVP でなければ null。</param>
public sealed record SnapshotPlayerReview(
    MatchId MatchId,
    PlayerId PlayerId,
    Name PlayerName,
    Position Position,
    PlayerAppearance Appearance,
    PlayerRating? Rating,
    MvpSelection? Mvp);

/// <summary>終わったヴェルディの試合に付けた戦術タグ1つ。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="TagId">タグ。</param>
/// <param name="TagName">タグの名前（マスタの、書き出したときの値）。</param>
/// <param name="Kind">タグの種類（良かった点か悪かった点か）。</param>
/// <param name="Source">付け方（AI の候補から選んだか、自分で選んだか）。</param>
public sealed record SnapshotReviewTag(MatchId MatchId, TagId TagId, Name TagName, TagKind Kind, TagSource Source);

/// <summary>終わったヴェルディの試合の、1チームのスタッツ。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="IsVerdy">ヴェルディのスタッツか（false なら相手）。</param>
/// <param name="Stats">スタッツ（入れていない項目は null）。</param>
public sealed record SnapshotTeamStats(MatchId MatchId, bool IsVerdy, TeamMatchStats Stats);

/// <summary>スナップショットの1つのファイルの記録（SnapshotRecords の1行）。</summary>
/// <param name="Location">保存した場所（snapshots/{書き出しの名前}/{表の名前}.csv）。</param>
/// <param name="Sha256">中身の SHA-256（小文字の16進数）。</param>
/// <param name="Rows">見出しを除いた行の数。</param>
public sealed record SnapshotFile(string Location, string Sha256, int Rows);

/// <summary>保存したスナップショットの記録。</summary>
/// <param name="Name">書き出しの名前（書き出した日時の UTC を、yyyyMMddTHHmmssfffZ の形にしたもの）。</param>
/// <param name="CreatedAt">書き出した日時（UTC）。</param>
/// <param name="Files">表ごとのファイル（決まった順）。</param>
public sealed record SnapshotRecord(string Name, DateTimeOffset CreatedAt, IReadOnlyList<SnapshotFile> Files);

/// <summary>学習用のスナップショットの保存と、SHA-256 の記録（実装は Blob Storage と SQL。作業指示書 4-2b）。</summary>
public interface ISnapshotStore
{
    /// <summary>
    /// 表ごとの CSV にして保存し、場所と SHA-256 と行の数を記録する。上書きはしない（同じ名前のファイルに違う中身がすでにあれば、例外）。
    /// <see cref="IUnitOfWork"/> とは別に、すぐに保存する（リポジトリの保存待ちの変更を一緒に保存しない）。
    /// </summary>
    Task<SnapshotRecord> SaveAsync(Snapshot snapshot, CancellationToken cancellationToken);
}
