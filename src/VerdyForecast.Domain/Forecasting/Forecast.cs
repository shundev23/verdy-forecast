using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Domain.Forecasting;

/// <summary>
/// モデルの予想（作業指示書の7章の Forecasts）。作るのは <see cref="MatchForecaster"/> だけ。DB から読み戻すときは
/// <see cref="Restore"/> を使う（Infrastructure だけが呼ぶ）。
/// 材料に使ったデータの時点（DataAsOf）は、必ずキックオフより前になる（データリーケージの防止）。
/// </summary>
public sealed class Forecast
{
    internal Forecast(
        MatchId matchId,
        Name modelVersionName,
        DateTimeOffset createdAt,
        DateTimeOffset dataAsOf,
        double homeRatingBefore,
        double awayRatingBefore,
        ExpectedGoals expectedGoals,
        ScoreDistribution distribution,
        Season eloStartSeason)
    {
        MatchId = matchId;
        ModelVersionName = modelVersionName;
        CreatedAt = createdAt;
        DataAsOf = dataAsOf;
        HomeRatingBefore = homeRatingBefore;
        AwayRatingBefore = awayRatingBefore;
        ExpectedGoals = expectedGoals;
        Distribution = distribution;
        EloStartSeason = eloStartSeason;
        MostLikelyScore = distribution.MostLikely(1)[0].Score;
    }

    public MatchId MatchId { get; }

    /// <summary>予想に使ったモデルのバージョンの名前。</summary>
    public Name ModelVersionName { get; }

    /// <summary>予想を作った日時（UTC）。</summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// 材料に使ったデータの時点（UTC）。この日時より後に始まった試合は使っていない。
    /// 作った日時と、キックオフの3時間前の、早いほう（評価手順書 9.4 で、キックオフより前になっていることを確かめる）。
    /// </summary>
    public DateTimeOffset DataAsOf { get; }

    /// <summary>ホームの試合前の Elo。</summary>
    public double HomeRatingBefore { get; }

    /// <summary>アウェイの試合前の Elo。</summary>
    public double AwayRatingBefore { get; }

    public ExpectedGoals ExpectedGoals { get; }

    /// <summary>スコアの分布（各チーム0〜10点）。</summary>
    public ScoreDistribution Distribution { get; }

    /// <summary>ホームから見た、勝ち・分け・負けの確率（分布を足し合わせたもの）。</summary>
    public MatchOutcomeProbabilities Outcomes => Distribution.Outcomes;

    /// <summary>いちばん確率の高いスコア（答え合わせでの、モデルの予想スコア）。</summary>
    public Score MostLikelyScore { get; }

    /// <summary>
    /// 予想を作ったときに、Elo の計算を実際に始めたシーズン（結果を1つ以上反映した、いちばん古いシーズン。<see cref="Ratings.EloReplayResult.StartSeason"/>）。
    /// 作ったときに記録して、あとで古いシーズンを取り込んでも変えない（作業指示書の 3-2b-2 の方針と 3-2b-3 で決めたこと）。
    /// </summary>
    public Season EloStartSeason { get; }

    /// <summary>
    /// 保存した予想を読み戻す（Infrastructure だけが呼ぶ。ArchitectureTests の DomainReadBackFactoryTests で確かめる）。
    /// 試合前の Elo は、差が有限でなければ失敗する（<see cref="GoalModelCoefficients.ExpectedGoalsFor"/> と同じ判定）。
    /// 期待得点と分布は、それぞれの型が確かめたもの。いちばん確率の高いスコアと、勝ち・分け・負けの確率は、分布から計算し直す。
    /// 材料の時点と作った日時の前後は確かめない（作るときに MatchForecaster が決めた値を、そのまま読み戻すため）。
    /// </summary>
    public static Result<Forecast> Restore(
        MatchId matchId,
        Name modelVersionName,
        DateTimeOffset createdAt,
        DateTimeOffset dataAsOf,
        double homeRatingBefore,
        double awayRatingBefore,
        ExpectedGoals expectedGoals,
        ScoreDistribution distribution,
        Season eloStartSeason)
    {
        ArgumentNullException.ThrowIfNull(modelVersionName);
        ArgumentNullException.ThrowIfNull(expectedGoals);
        ArgumentNullException.ThrowIfNull(distribution);
        ArgumentNullException.ThrowIfNull(eloStartSeason);

        // 差が有限なら、どちらの値も有限。それぞれが有限でも、差があふれる値は弾く
        if (!double.IsFinite(homeRatingBefore - awayRatingBefore))
        {
            return Result.Failure<Forecast>(ForecastErrors.InvalidRating);
        }

        return Result.Success(new Forecast(
            matchId,
            modelVersionName,
            createdAt,
            dataAsOf,
            homeRatingBefore,
            awayRatingBefore,
            expectedGoals,
            distribution,
            eloStartSeason));
    }

    /// <summary>
    /// Elo の慣らしのシーズン（作業指示書 D4）の予想か。Elo の計算を始めたシーズンの試合の予想は、Elo を 1500 から始めたばかりなので、
    /// 答え合わせでモデルの評価に使わない。match は、この予想の試合（違う試合なら、プログラムの誤りとして例外）。
    /// </summary>
    public bool IsBurnInFor(Match match)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (match.Id != MatchId)
        {
            throw new ArgumentException("この予想とは別の試合です。", nameof(match));
        }

        return match.Season == EloStartSeason;
    }

    /// <summary>
    /// 画面に見せる予想と、答え合わせに使う予想を選ぶ（作業指示書の 3-2b-2 の方針で決めたこと）。その試合の予想のうち、
    /// 作った日時が今のキックオフより前で、いちばん新しいもの（同じ日時なら、あとに並んでいるもの）。なければ null。
    /// 比べるのは、作ったときのキックオフではなく今のキックオフ（キックオフの日時は、取り込みであとから早まることがあるため）。
    /// forecasts は、どれも match の試合の予想（違う試合のものがあれば、プログラムの誤りとして例外）。並びの順は問わない。
    /// </summary>
    public static Forecast? LatestBefore(Match match, IEnumerable<Forecast> forecasts)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(forecasts);

        Forecast? latest = null;
        foreach (var forecast in forecasts)
        {
            if (forecast.MatchId != match.Id)
            {
                throw new ArgumentException("ほかの試合の予想が入っています。", nameof(forecasts));
            }

            if (forecast.CreatedAt < match.Kickoff.Utc && (latest is null || forecast.CreatedAt >= latest.CreatedAt))
            {
                latest = forecast;
            }
        }

        return latest;
    }
}
