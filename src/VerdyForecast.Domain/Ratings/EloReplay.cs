using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Domain.Ratings;

/// <summary>日程から決めた、1つのシーズン（最初の試合の日時と、出るチーム）。</summary>
/// <param name="Season">シーズン。</param>
/// <param name="FirstKickoff">そのシーズンの最初の試合のキックオフ（UTC）。</param>
/// <param name="Teams">そのシーズンに出るチーム。</param>
public sealed record SeasonSchedule(Season Season, DateTimeOffset FirstKickoff, IReadOnlyCollection<TeamId> Teams);

/// <summary>計算し直した結果。</summary>
/// <param name="Ratings">最後に始めたシーズンの、全チームの値（反映した試合のあと）。</param>
/// <param name="Changes">反映した試合ごとの、前と後の値（反映した順）。</param>
/// <param name="StartSeason">
/// 実際に計算を始めたシーズン。結果を1つ以上反映した、いちばん古いシーズンで、1つも反映していなければ、最後に始めたシーズン
/// （日程だけのシーズンでは、全チームが 1500 のまま次のシーズンに引き継がれるので、計算を始めたことにならない）。
/// Elo の慣らしのシーズン（作業指示書 D4。答え合わせでモデルを外すシーズン）の判定に使う（3-2b-3）。
/// </param>
public sealed record EloReplayResult(IReadOnlyDictionary<TeamId, double> Ratings, IReadOnlyList<RatingChange> Changes, Season StartSeason);

/// <summary>
/// Elo レーティングを、試合の日程と結果から最初から計算し直す手順（作業指示書 2-5、2-8、3-2）。
/// モデルの予想（<see cref="Forecasting.MatchForecaster"/>）と、レーティングの計算し直し（Application の RecalculateRatings）の両方で使い、
/// 予想に使う値と保存する値の計算の手順をそろえる。
/// </summary>
public static class EloReplay
{
    /// <summary>
    /// シーズンの順番（最初の試合の日時の順。同じならシーズンの名前の順）と、各シーズンのチーム。
    /// 日程（終わっていない試合も含む）から決める（日程はシーズンの前に発表されるので、リーケージにならない）。
    /// チームの並び順は結果に影響しない（<see cref="RatingTable"/> が平均をチームの ID の順に足す）。
    /// </summary>
    public static IReadOnlyList<SeasonSchedule> SeasonsOf(IEnumerable<Match> schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return schedule
            .GroupBy(m => m.Season)
            .Select(g => new SeasonSchedule(
                g.Key,
                g.Min(m => m.Kickoff.Utc),
                g.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct().ToList()))
            .OrderBy(s => s.FirstKickoff)
            .ThenBy(s => s.Season.Value, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Elo を最初から計算し直す。schedule の試合からシーズンの順番とチームを決めて、throughSeason までのシーズンを順に始め
    /// （あとのシーズンは始めない）、終わっていてキックオフが dataAsOf 以前の試合を、キックオフの順（同じなら試合の ID の順）に反映する。
    /// throughSeason は、schedule の試合のシーズンのどれか（ないときはプログラムの誤り）。
    /// 日程の誤りで、前のシーズンの試合があとのシーズンの開幕より後にあるときなどは、失敗を返す（<see cref="RatingErrors.OutOfOrder"/>）。
    /// </summary>
    public static Result<EloReplayResult> Run(IReadOnlyCollection<Match> schedule, EloSettings elo, Season throughSeason, DateTimeOffset dataAsOf)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(elo);
        ArgumentNullException.ThrowIfNull(throughSeason);

        var seasons = SeasonsOf(schedule);
        var lastIndex = seasons.ToList().FindIndex(s => s.Season == throughSeason);
        if (lastIndex < 0)
        {
            throw new ArgumentException("日程にないシーズンです。", nameof(throughSeason));
        }

        var table = RatingTable.Create(elo);
        var changes = new List<RatingChange>();
        Season? startSeason = null;
        foreach (var season in seasons.Take(lastIndex + 1))
        {
            var started = table.StartSeason(season.Season, season.Teams);
            if (started.IsFailure)
            {
                return Result.Failure<EloReplayResult>(started.Error);
            }

            var playedBeforeCutoff = schedule
                .Where(m => m.Season == season.Season && m.Score is not null && m.Kickoff.Utc <= dataAsOf)
                .OrderBy(m => m.Kickoff.Utc)
                .ThenBy(m => m.Id.Value);
            foreach (var match in playedBeforeCutoff)
            {
                var applied = table.Apply(match);
                if (applied.IsFailure)
                {
                    return Result.Failure<EloReplayResult>(applied.Error);
                }

                changes.Add(applied.Value);
                startSeason ??= season.Season;
            }
        }

        return Result.Success(new EloReplayResult(new Dictionary<TeamId, double>(table.Ratings), changes, startSeason ?? throughSeason));
    }
}
