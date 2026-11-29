using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Predictions;

/// <summary>画面 S2 に出す、自分の予想の中身。</summary>
/// <param name="Choice">3択（勝ち・分け・負け）。</param>
/// <param name="PredictedScore">予想スコア（ヴェルディから見た向き）。</param>
/// <param name="Percentages">自分が入れた％。入れていなければ null。</param>
/// <param name="EvaluationPercentages">評価に使う確率（％を入れていなければ、D8 のルールで直した値）。</param>
/// <param name="EvaluationSource">評価に使う確率の出どころ。</param>
/// <param name="EnteredAt">最初に入れた日時（UTC）。</param>
/// <param name="UpdatedAt">最後に変更した日時（UTC）。</param>
/// <param name="ModelRevealedAt">モデルの予想を初めて見せた日時（UTC）。まだ見せていなければ null。</param>
/// <param name="SnapshotAtModelReveal">モデルの予想を初めて見せたときの予想の写し（見る前の予想）。まだ見せていなければ null。</param>
/// <param name="ChangedAfterModelRevealed">モデルの予想を見せたあとに、予想を変えたか（写しと比べる）。</param>
/// <param name="CanDelete">今、消せるか（キックオフより前で、モデルの予想をまだ見せていない）。</param>
public sealed record MyPredictionDetails(
    TeamOutcome Choice,
    TeamScore PredictedScore,
    OutcomePercentages? Percentages,
    OutcomePercentages EvaluationPercentages,
    EvaluationPercentagesSource EvaluationSource,
    DateTimeOffset EnteredAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ModelRevealedAt,
    PredictionSnapshot? SnapshotAtModelReveal,
    bool ChangedAfterModelRevealed,
    bool CanDelete);

/// <summary>画面 S2（試合前の予想）。モデルの予想は入れない（脅威モデルの T11）。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="Kickoff">キックオフの日時（UTC）。</param>
/// <param name="Season">シーズン。</param>
/// <param name="Status">試合の状態。</param>
/// <param name="VerdySide">ヴェルディが、ホームとアウェイのどちらか。</param>
/// <param name="OpponentId">相手のチーム。</param>
/// <param name="OpponentName">相手のチームの名前。</param>
/// <param name="IsOpen">今、予想を入れたり変えたりできるか（予定の状態で、キックオフより前。できなければ、画面は見るだけ）。</param>
/// <param name="Prediction">自分の予想。まだ入れていなければ null。</param>
public sealed record MyPredictionView(
    MatchId MatchId,
    DateTimeOffset Kickoff,
    Season Season,
    MatchStatus Status,
    Side VerdySide,
    TeamId OpponentId,
    Name OpponentName,
    bool IsOpen,
    MyPredictionDetails? Prediction);

/// <summary>
/// 画面 S2（試合前の予想）に、ヴェルディの試合と自分の予想を出す（作業指示書 3-2b-2）。読むだけで、何も書き込まない。
/// 次の試合だけでなく、キックオフを過ぎた試合（見るだけ）にも使う。モデルの出力は読まず、返さない
/// （脅威モデルの T11。依存ルールのテストの ScreenReadTests でも確かめる）。
/// </summary>
public sealed class GetMyPrediction(
    IMatchRepository matches,
    ITeamRepository teams,
    IMyPredictionRepository predictions,
    VerdyTeamSettings verdyTeam,
    TimeProvider clock)
{
    public async Task<Result<MyPredictionView>> ExecuteAsync(MatchId matchId, CancellationToken cancellationToken)
    {
        var match = await matches.FindAsync(matchId, cancellationToken);
        if (match is null)
        {
            return Result.Failure<MyPredictionView>(ApplicationErrors.MatchNotFound);
        }

        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<MyPredictionView>(ApplicationErrors.VerdyNotRegistered);
        }

        var verdySide = match.SideOf(verdyTeamId.Value);
        if (verdySide is null)
        {
            return Result.Failure<MyPredictionView>(PredictionErrors.NotVerdyMatch);
        }

        var opponentId = verdySide == Side.Home ? match.AwayTeamId : match.HomeTeamId;
        var opponent = await teams.FindAsync(opponentId, cancellationToken)
            ?? throw new InvalidOperationException("試合のチームが、チームの一覧にありません: " + opponentId.Value);
        var prediction = await predictions.FindByMatchAsync(match.Id, cancellationToken);

        // 入れられるかと消せるかを、同じ時刻で決める（キックオフの瞬間に読むと、片方だけが変わることがあるため）
        var now = new InstantClock(clock.GetUtcNow());
        return Result.Success(new MyPredictionView(
            match.Id,
            match.Kickoff.Utc,
            match.Season,
            match.Status,
            verdySide.Value,
            opponentId,
            opponent.Name,
            match.IsOpenForPredictions(now),
            prediction is null ? null : DetailsOf(prediction, match, now)));
    }

    private static MyPredictionDetails DetailsOf(MyPrediction prediction, Match match, TimeProvider now) =>
        new(
            prediction.Choice,
            prediction.PredictedScore,
            prediction.Percentages,
            prediction.EvaluationPercentages,
            prediction.EvaluationSource,
            prediction.EnteredAt,
            prediction.UpdatedAt,
            prediction.ModelRevealedAt,
            prediction.SnapshotAtModelReveal,
            prediction.ChangedAfterModelRevealed,
            prediction.CheckCanDelete(match, now).IsSuccess);

    // 一度読んだ時刻を返し続ける時計（1回の取得の中で、判定の時刻をそろえる）
    private sealed class InstantClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
