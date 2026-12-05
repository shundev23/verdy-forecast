using System.Diagnostics.CodeAnalysis;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Domain.Predictions;

/// <summary>
/// 試合前の自分の予想（ヴェルディから見た向き）。1試合に1つ。
/// 入れる・変える・消すことができるのは、試合が予定の状態で、今がキックオフより前のときだけ（作業指示書 2-3）。
/// ロックはキックオフの時刻で判定するので、ロックの瞬間に動く処理はない。
/// モデルの予想を見せたら、その日時と、そのときの予想の写しを記録する。見せたあとも変えられるが、消すことはできない（脅威モデルの T11）。
/// </summary>
public sealed class MyPrediction
{
    /// <summary>予想スコアの、各チームの得点の上限（作業指示書 D10。モデルが計算するスコアの分布と同じ、0〜10点）。</summary>
    public const int MaxGoals = 10;

    // DB から読み戻すときだけ使う（EF Core が、ここで作ったあとに、すべての値を入れる。複合型の値は、コンストラクターの引数で受け取れないため）。
    // ほかのコードから呼べないように private のままにする（ArchitectureTests の DomainReadBackConstructorTests）
    private MyPrediction()
    {
        PredictedScore = null!;
        EvaluationPercentages = null!;
    }

    private MyPrediction(
        MatchId matchId,
        TeamOutcome choice,
        TeamScore predictedScore,
        OutcomePercentages? percentages,
        DateTimeOffset now)
    {
        MatchId = matchId;
        EnteredAt = now;
        Apply(choice, predictedScore, percentages, now);
    }

    public MatchId MatchId { get; private set; }

    /// <summary>3択（勝ち・分け・負け）。必須。</summary>
    public TeamOutcome Choice { get; private set; }

    /// <summary>予想スコア（ヴェルディの得点、相手の得点）。必須。</summary>
    public TeamScore PredictedScore { get; private set; }

    /// <summary>自分が入れた％（任意）。入れていなければ null。</summary>
    public OutcomePercentages? Percentages { get; private set; }

    /// <summary>
    /// 評価に使う確率。％を入れたときはその値、入れていないときは D8 のルールで直した値。
    /// 入れたときと、内容を変えたときに決め直す（同じ内容で変えたときは決め直さない）。キックオフ以降は変更できないので、
    /// キックオフ時点の値がそのまま残る。
    /// </summary>
    public OutcomePercentages EvaluationPercentages { get; private set; }

    public EvaluationPercentagesSource EvaluationSource { get; private set; }

    /// <summary>最初に入れた日時（UTC）。</summary>
    public DateTimeOffset EnteredAt { get; private set; }

    /// <summary>
    /// 最後に変更した日時（UTC）。キックオフより前であることを、評価のときに確かめる（評価手順書 9.4）。
    /// 同じ内容で変えたときは、変わらない。
    /// </summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// モデルの予想を初めて見せた日時（UTC）。まだ見せていなければ null（脅威モデルの T11）。
    /// 見せたあとも、キックオフまでは予想を変えられる。答え合わせは、見せたときの写し（<see cref="SnapshotAtModelReveal"/>）と、
    /// 最後の予想の両方で行う。
    /// </summary>
    public DateTimeOffset? ModelRevealedAt { get; private set; }

    /// <summary>
    /// モデルの予想を初めて見せたときの、予想の写し（答え合わせの「見る前の予想」）。まだ見せていなければ null。
    /// 見せた日時と一緒に記録して、そのあとは変えない（見せた日時があるときは、必ず写しもある）。
    /// </summary>
    public PredictionSnapshot? SnapshotAtModelReveal { get; private set; }

    /// <summary>
    /// モデルの予想を見せたあとに、予想を変えたか。見せたときの写しと、今の予想を比べる
    /// （変えて元に戻したときは、変えていないとみなす。答え合わせの「見る前の予想」と「最後の予想」の中身が違うときに true。
    /// 作業指示書の 3-2b-2 の方針で決めたこと）。
    /// </summary>
    /// <remarks>3択は予想スコアから決まる（<see cref="Validate"/> で確かめている）ので、予想スコアと％を比べる。record なので、値で比べる。</remarks>
    public bool ChangedAfterModelRevealed =>
        SnapshotAtModelReveal is { } snapshot && (snapshot.PredictedScore != PredictedScore || snapshot.Percentages != Percentages);

    /// <summary>予想を入れる。現在時刻は TimeProvider から1回だけ読む。</summary>
    public static Result<MyPrediction> Create(
        Match match,
        TeamId verdyTeamId,
        TeamOutcome choice,
        TeamScore predictedScore,
        OutcomePercentages? percentages,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(clock);
        Guard.Defined(choice);
        ArgumentNullException.ThrowIfNull(predictedScore);

        if (match.SideOf(verdyTeamId) is null)
        {
            return Result.Failure<MyPrediction>(PredictionErrors.NotVerdyMatch);
        }

        var now = clock.GetUtcNow();
        var error = CheckOpen(match, now) ?? Validate(choice, predictedScore, percentages);
        if (error is not null)
        {
            return Result.Failure<MyPrediction>(error);
        }

        return Result.Success(new MyPrediction(match.Id, choice, predictedScore, percentages, now));
    }

    /// <summary>
    /// 予想を変える。ロック中や、内容が正しくないときは、何も変えずに失敗を返す。
    /// 今と同じ内容のときは、何も変えずに成功を返す（最後に変更した日時も変えない）。
    /// </summary>
    public Result Change(
        Match match,
        TeamOutcome choice,
        TeamScore predictedScore,
        OutcomePercentages? percentages,
        TimeProvider clock)
    {
        EnsureSameMatch(match);
        ArgumentNullException.ThrowIfNull(clock);
        Guard.Defined(choice);
        ArgumentNullException.ThrowIfNull(predictedScore);

        var now = clock.GetUtcNow();
        var error = CheckOpen(match, now) ?? Validate(choice, predictedScore, percentages);
        if (error is not null)
        {
            return Result.Failure(error);
        }

        // 3択は予想スコアから決まる（Validate で確かめた）ので、スコアと％を比べる。record なので、値で比べる
        if (predictedScore == PredictedScore && percentages == Percentages)
        {
            return Result.Success();
        }

        Apply(choice, predictedScore, percentages, now);
        return Result.Success();
    }

    /// <summary>
    /// 予想を消してよいか。実際に消すのは、保存を受け持つ側（Application と Infrastructure）。
    /// モデルの予想を見せたあとは消せない（消して入れ直すと、見せたあとに変えたことが分からなくなるため。脅威モデルの T11）。
    /// </summary>
    public Result CheckCanDelete(Match match, TimeProvider clock)
    {
        EnsureSameMatch(match);
        ArgumentNullException.ThrowIfNull(clock);

        var error = CheckOpen(match, clock.GetUtcNow()) ?? (ModelRevealedAt is null ? null : PredictionErrors.ModelRevealed);
        return error is null ? Result.Success() : Result.Failure(error);
    }

    /// <summary>
    /// モデルの予想を見せたことを記録する。記録するのは初めてのときだけで、見せた日時と、そのときの予想の写しを残す。
    /// 2回目以降は何もしない。キックオフのあとに初めて見せたときも記録する（予想はもう変えられないので、写しは最後の予想と同じになる）。
    /// 予想を実際に見せるときだけ呼ぶ（見せられなかったときに呼ぶと、消せなくなり、写しもそこで決まってしまう。脅威モデルの T11）。
    /// </summary>
    public void RecordModelRevealed(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (ModelRevealedAt is not null)
        {
            return;
        }

        ModelRevealedAt = clock.GetUtcNow();
        SnapshotAtModelReveal = new PredictionSnapshot(Choice, PredictedScore, Percentages, EvaluationPercentages, EvaluationSource, UpdatedAt);
    }

    private static DomainError? CheckOpen(Match match, DateTimeOffset now) =>
        match.IsOpenForPredictionsAt(now) ? null : PredictionErrors.Locked;

    private static DomainError? Validate(TeamOutcome choice, TeamScore predictedScore, OutcomePercentages? percentages)
    {
        if (predictedScore.GoalsFor > MaxGoals || predictedScore.GoalsAgainst > MaxGoals)
        {
            return PredictionErrors.TooManyGoals;
        }

        if (predictedScore.Outcome != choice)
        {
            return PredictionErrors.ScoreDoesNotMatchChoice;
        }

        if (percentages is not null && !percentages.IsHighest(choice))
        {
            return PredictionErrors.ChoiceNotHighest;
        }

        return null;
    }

    [MemberNotNull(nameof(PredictedScore), nameof(EvaluationPercentages))]
    private void Apply(TeamOutcome choice, TeamScore predictedScore, OutcomePercentages? percentages, DateTimeOffset now)
    {
        Choice = choice;
        PredictedScore = predictedScore;
        Percentages = percentages;
        EvaluationPercentages = percentages ?? PercentageConversion.FromChoiceV1(choice);
        EvaluationSource = percentages is null
            ? EvaluationPercentagesSource.ConvertedByRuleV1
            : EvaluationPercentagesSource.Entered;
        UpdatedAt = now;
    }

    private void EnsureSameMatch(Match match)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (match.Id != MatchId)
        {
            throw new ArgumentException("この予想とは別の試合です。", nameof(match));
        }
    }
}
