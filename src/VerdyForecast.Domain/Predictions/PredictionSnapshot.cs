using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Domain.Predictions;

/// <summary>
/// 自分の予想の中身の写し。モデルの予想を初めて見せたときに残して、そのあとは変えない
/// （答え合わせの「見る前の予想」。v3 のアンサンブルにも使う。作業指示書の 3-2b で決めたこと）。
/// 作るのは <see cref="MyPrediction.RecordModelRevealed"/> だけ（DB からは、EF Core が読み戻し用のコンストラクターで読み戻す）。
/// </summary>
public sealed record PredictionSnapshot
{
    // DB から読み戻すときだけ使う（EF Core が、ここで作ったあとに、すべての値を入れる。複合型の値は、コンストラクターの引数で受け取れないため）。
    // ほかのコードから呼べないように private のままにする（ArchitectureTests の DomainReadBackConstructorTests）
    private PredictionSnapshot()
    {
        PredictedScore = null!;
        EvaluationPercentages = null!;
    }

    internal PredictionSnapshot(
        TeamOutcome choice,
        TeamScore predictedScore,
        OutcomePercentages? percentages,
        OutcomePercentages evaluationPercentages,
        EvaluationPercentagesSource evaluationSource,
        DateTimeOffset updatedAt)
    {
        Choice = choice;
        PredictedScore = predictedScore;
        Percentages = percentages;
        EvaluationPercentages = evaluationPercentages;
        EvaluationSource = evaluationSource;
        UpdatedAt = updatedAt;
    }

    /// <summary>3択（勝ち・分け・負け）。</summary>
    public TeamOutcome Choice { get; }

    /// <summary>予想スコア（ヴェルディの得点、相手の得点）。</summary>
    public TeamScore PredictedScore { get; }

    /// <summary>自分が入れた％。入れていなければ null。</summary>
    public OutcomePercentages? Percentages { get; }

    /// <summary>評価に使う確率（写したときの値。あとで D8 のルールを変えても、この値は変わらない）。</summary>
    public OutcomePercentages EvaluationPercentages { get; }

    public EvaluationPercentagesSource EvaluationSource { get; }

    /// <summary>
    /// この中身にした日時（写したときの、最後に変更した日時。UTC）。
    /// 答え合わせでは、この日時が今のキックオフより前かを確かめる（評価手順書 9.4）。
    /// </summary>
    public DateTimeOffset UpdatedAt { get; }
}
