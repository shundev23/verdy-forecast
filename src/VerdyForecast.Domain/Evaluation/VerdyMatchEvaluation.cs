using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Domain.Evaluation;

/// <summary>
/// ヴェルディの試合の答え合わせの組み立て（作業指示書 3-2b-3）。1試合ごとに、どの対象の行を作るかを決める。
/// アプリの答え合わせは、ヴェルディの試合だけ（作業指示書の 3-2b で決めたこと。J1 全体の検証は analysis/ で行う）。
/// </summary>
public static class VerdyMatchEvaluation
{
    /// <summary>答え合わせする試合: 終わったヴェルディの試合（キックオフの順。同じ日時なら試合の ID の順）。</summary>
    public static IReadOnlyList<Match> TargetsOf(IEnumerable<Match> schedule, TeamId verdyTeamId)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return schedule
            .Where(m => m.Status == MatchStatus.Finished && m.SideOf(verdyTeamId) is not null)
            .OrderBy(m => m.Kickoff.Utc)
            .ThenBy(m => m.Id.Value)
            .ToList();
    }

    /// <summary>
    /// 終わったヴェルディの試合1つを答え合わせして、対象の順（<see cref="EvaluationSubject"/> の順）に行を返す。
    /// 行を作るのは、次のものだけ。
    /// モデル: 作った日時が今のキックオフより前の、最後の予想（<see cref="Forecast.LatestBefore"/>）があり、Elo の慣らしのシーズンの予想でないとき。
    /// 自分の予想（見る前と最後）: 予想があり、その版が今のキックオフより前のものとき（<see cref="Evaluator.EvaluateMyPrediction"/>）。
    /// 一様のベースライン: いつも。リーグ平均の頻度: 前のシーズンまでの結果があるとき（<see cref="Baselines.LeagueFrequencyFor"/>）。
    /// ただし、始まってから中断した試合（<see cref="Match.WasSuspended"/>）は答え合わせしないので、どの行も作らない
    /// （自分の予想は最初のキックオフでロックしたままだが、モデルは日時を決め直したあとも予想を作るので、公平に比べられないため。3-2c）。
    /// 成績のまとめでは、終わった試合には数えるが、比べた試合には入らない。
    /// match が終わったヴェルディの試合でないとき、forecasts や prediction が別の試合のものときは、プログラムの誤りとして例外
    /// （forecasts のときは <see cref="Forecast.LatestBefore"/>、prediction のときは <see cref="Evaluator.EvaluateMyPrediction"/> が出す。
    /// 中断した試合では、prediction のときは、ここで出す）。
    /// </summary>
    /// <param name="match">答え合わせする試合。</param>
    /// <param name="schedule">すべての試合（リーグ平均の頻度を出すため。match も含む）。</param>
    /// <param name="verdyTeamId">ヴェルディのチーム。</param>
    /// <param name="forecasts">その試合のモデルの予想すべて（作った日時の順。同じ日時なら足した順）。</param>
    /// <param name="prediction">その試合の自分の予想。入れていなければ null。</param>
    public static IReadOnlyList<MatchEvaluation> Evaluate(
        Match match,
        IReadOnlyCollection<Match> schedule,
        TeamId verdyTeamId,
        IEnumerable<Forecast> forecasts,
        MyPrediction? prediction)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(forecasts);
        if (match.Status != MatchStatus.Finished || match.SideOf(verdyTeamId) is null)
        {
            throw new ArgumentException("終わったヴェルディの試合ではありません。", nameof(match));
        }

        // 別の試合の予想が混ざっていないかは、中断した試合でも確かめる（プログラムの誤りを見逃さないように）
        var forecast = Forecast.LatestBefore(match, forecasts);
        if (match.WasSuspended)
        {
            if (prediction is not null && prediction.MatchId != match.Id)
            {
                throw new ArgumentException("この予想とは別の試合です。", nameof(match));
            }

            return [];
        }

        var rows = new List<MatchEvaluation>();
        if (forecast is not null && Evaluator.EvaluateModel(forecast, match) is { IsSuccess: true } model)
        {
            rows.Add(new MatchEvaluation(
                match.Id,
                EvaluationSubject.Model,
                model.Value,
                new UsedForecast(forecast.ModelVersionName, forecast.CreatedAt, forecast.DataAsOf)));
        }

        if (prediction is not null)
        {
            AddMyPrediction(rows, prediction, MyPredictionVersion.BeforeModelReveal, EvaluationSubject.MyPredictionBeforeReveal, match, verdyTeamId);
            AddMyPrediction(rows, prediction, MyPredictionVersion.Final, EvaluationSubject.MyPredictionFinal, match, verdyTeamId);
        }

        rows.Add(new MatchEvaluation(match.Id, EvaluationSubject.UniformBaseline, Evaluator.EvaluateBaseline(Baselines.Uniform, match).Value, Forecast: null));

        var leagueFrequency = Baselines.LeagueFrequencyFor(match.Season, schedule);
        if (leagueFrequency.IsSuccess)
        {
            rows.Add(new MatchEvaluation(
                match.Id,
                EvaluationSubject.LeagueFrequencyBaseline,
                Evaluator.EvaluateBaseline(leagueFrequency.Value, match).Value,
                Forecast: null));
        }

        return rows;
    }

    private static void AddMyPrediction(
        List<MatchEvaluation> rows,
        MyPrediction prediction,
        MyPredictionVersion version,
        EvaluationSubject subject,
        Match match,
        TeamId verdyTeamId)
    {
        var evaluated = Evaluator.EvaluateMyPrediction(prediction, version, match, verdyTeamId);
        if (evaluated.IsSuccess)
        {
            rows.Add(new MatchEvaluation(match.Id, subject, evaluated.Value, Forecast: null));
        }
    }
}
