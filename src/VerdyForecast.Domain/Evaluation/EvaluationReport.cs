using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Domain.Evaluation;

/// <summary>ベースラインの成績（平均だけ。的中数は出さない。一様のベースラインは、いつも的中になるため）。</summary>
/// <param name="MeanRps">RPS の平均。</param>
/// <param name="MeanBrier">Brier スコアの平均。</param>
/// <param name="MeanLogLoss">対数損失の平均。</param>
public sealed record BaselineSummary(double MeanRps, double MeanBrier, double MeanLogLoss);

/// <summary>
/// 比べる相手がそろった試合（モデル、自分の見る前と最後、ベースライン2つの5つがある試合）だけでの成績。
/// どの対象も、同じ試合の組で計算する（比べる試合が対象ごとに違うと、公平に比べられないため）。
/// </summary>
/// <param name="MatchCount">比べた試合の数。</param>
/// <param name="Model">モデル。</param>
/// <param name="MyPredictionBeforeReveal">自分の予想（モデルの予想を見る前）。</param>
/// <param name="MyPredictionFinal">自分の予想（最後）。</param>
/// <param name="UniformBaseline">一様のベースライン。</param>
/// <param name="LeagueFrequencyBaseline">リーグ平均の頻度のベースライン。</param>
public sealed record PairedSummary(
    int MatchCount,
    EvaluationSummary Model,
    EvaluationSummary MyPredictionBeforeReveal,
    EvaluationSummary MyPredictionFinal,
    BaselineSummary UniformBaseline,
    BaselineSummary LeagueFrequencyBaseline);

/// <summary>1つのシーズンの成績。</summary>
/// <param name="Season">シーズン。</param>
/// <param name="FinishedMatchCount">そのシーズンの、終わったヴェルディの試合の数（比べた試合の数との差が、比べられなかった試合）。</param>
/// <param name="Paired">比べた試合だけでの成績。比べた試合が1つもなければ null。</param>
public sealed record SeasonEvaluation(Season Season, int FinishedMatchCount, PairedSummary? Paired)
{
    /// <summary>比べた試合の数。</summary>
    public int PairedMatchCount => Paired?.MatchCount ?? 0;
}

/// <summary>成績のまとめ（画面 S4。作業指示書 3-2b-3）。</summary>
/// <param name="Seasons">終わったヴェルディの試合があるシーズン（古い順。順番は Elo の計算と同じく、最初の試合の日時の順）。</param>
/// <param name="Overall">全シーズンを通した成績。比べた試合が1つもなければ null（「まだない」）。</param>
public sealed record EvaluationReport(IReadOnlyList<SeasonEvaluation> Seasons, PairedSummary? Overall)
{
    // 比べる相手がそろったとみなす対象（5つ全部）
    private static readonly EvaluationSubject[] _allSubjects = Enum.GetValues<EvaluationSubject>();

    /// <summary>
    /// 保存した答え合わせの結果から、成績のまとめを作る。使うのは、今の終わったヴェルディの試合の結果だけ
    /// （ヴェルディのチームを取り込み直したなどで残った、ほかの試合の結果は使わない）。
    /// 1つの試合の1つの対象に、結果が2つ以上あるのはデータの誤りなので、例外にする。
    /// </summary>
    public static EvaluationReport Build(IReadOnlyCollection<Match> schedule, TeamId verdyTeamId, IEnumerable<MatchEvaluation> evaluations)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(evaluations);

        var targets = VerdyMatchEvaluation.TargetsOf(schedule, verdyTeamId);
        var targetIds = targets.Select(m => m.Id).ToHashSet();
        var rowsByMatch = evaluations
            .Where(e => targetIds.Contains(e.MatchId))
            .GroupBy(e => e.MatchId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(e => e.Subject, e => e.Evaluation));

        // 5つの対象がそろった試合だけを比べる
        var paired = targets
            .Where(m => rowsByMatch.TryGetValue(m.Id, out var rows) && _allSubjects.All(rows.ContainsKey))
            .ToDictionary(m => m.Id, m => rowsByMatch[m.Id]);

        var seasons = EloReplay.SeasonsOf(schedule)
            .Select(s => s.Season)
            .Where(season => targets.Any(m => m.Season == season))
            .Select(season =>
            {
                var finished = targets.Where(m => m.Season == season).ToList();
                return new SeasonEvaluation(season, finished.Count, Summarize([.. finished.Where(m => paired.ContainsKey(m.Id)).Select(m => paired[m.Id])]));
            })
            .ToList();

        return new EvaluationReport(seasons, Summarize([.. paired.Values]));
    }

    // 比べた試合の、対象ごとの平均など。比べた試合がなければ null
    private static PairedSummary? Summarize(IReadOnlyList<Dictionary<EvaluationSubject, PredictionEvaluation>> matches)
    {
        if (matches.Count == 0)
        {
            return null;
        }

        return new PairedSummary(
            matches.Count,
            Prediction(matches, EvaluationSubject.Model),
            Prediction(matches, EvaluationSubject.MyPredictionBeforeReveal),
            Prediction(matches, EvaluationSubject.MyPredictionFinal),
            Baseline(matches, EvaluationSubject.UniformBaseline),
            Baseline(matches, EvaluationSubject.LeagueFrequencyBaseline));
    }

    // 1件以上あるので、失敗しない
    private static EvaluationSummary Prediction(IReadOnlyList<Dictionary<EvaluationSubject, PredictionEvaluation>> matches, EvaluationSubject subject) =>
        EvaluationSummary.From([.. matches.Select(m => m[subject])]).Value;

    private static BaselineSummary Baseline(IReadOnlyList<Dictionary<EvaluationSubject, PredictionEvaluation>> matches, EvaluationSubject subject)
    {
        var scores = matches.Select(m => m[subject].Outcome).ToList();
        return new BaselineSummary(scores.Average(s => s.Rps), scores.Average(s => s.Brier), scores.Average(s => s.LogLoss));
    }
}
