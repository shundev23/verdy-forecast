using VerdyForecast.Application.Common;
using VerdyForecast.Application.Evaluation;
using VerdyForecast.Application.Forecasts;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Ratings;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.MatchResults;

/// <summary>シーズンを取り込んで、計算し直した結果。</summary>
/// <param name="Import">取り込みの結果。</param>
/// <param name="Ratings">レーティングの計算し直しの結果。取り込まなかったときは null。</param>
/// <param name="Forecast">予想の作り直しの結果。取り込まなかったときと、取り込んだあともヴェルディのチームがないときは null。</param>
/// <param name="Evaluation">答え合わせの結果。呼ばなかったときは null（<paramref name="Forecast"/> と同じ）。</param>
public sealed record SeasonSync(SeasonImport Import, RatingsRecalculation? Ratings, ForecastUpdate? Forecast, EvaluationUpdate? Evaluation);

/// <summary>
/// シーズンを取り込んで、レーティング、予想、答え合わせを計算し直し、1回で保存する（作業指示書 3-2c）。
/// 本番を始めたとき、新しいシーズン、過去のシーズン、日程の変更の取り込みに使う（呼ぶのは 7-2 のタイマーと、手で呼ぶ入口）。
/// 予想と答え合わせは、取り込んだあともヴェルディのチームがないときだけ呼ばない（ヴェルディが J1 にいない過去のシーズンだけを入れたとき。
/// どちらの段階も、試合があるのにヴェルディのチームがないと失敗にするため）。ヴェルディのチームがあれば呼ぶ
/// （過去のシーズンを入れると、リーグ平均の頻度や、次の試合の予想の Elo の計算を始めたシーズンが変わるため）。
/// 取得元から取れなかったときは、ほかの段階も呼ばずに、DB の変更は何も保存しない（取得を試した記録は残る。原本は、受け取れたときだけ残る）。
/// どれかの段階が失敗したとき（日程の誤りなど）は、取り込みも含めて DB の変更は保存せずに、その失敗を返す（誤ったシーズンを入れないため。
/// 原本と取得を試した記録は残り、取得を試した記録は取れたことになる。失敗に気づくのは、呼ぶ側のログとアラート。作業指示書 3-2c の 7-2 への申し送り）。
/// </summary>
public sealed class SyncSeason(
    ImportSeason importSeason,
    RecalculateRatings recalculateRatings,
    UpdateForecast updateForecast,
    EvaluateMatches evaluateMatches,
    ITeamRepository teams,
    IUnitOfWork unitOfWork,
    VerdyTeamSettings verdyTeam)
{
    public async Task<Result<SeasonSync>> ExecuteAsync(Season season, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(season);
        var import = await importSeason.StageAsync(season, cancellationToken);
        if (import.Outcome == StageOutcome.Skipped)
        {
            return Result.Success(new SeasonSync(import, Ratings: null, Forecast: null, Evaluation: null));
        }

        var ratings = await recalculateRatings.StageAsync(cancellationToken);
        if (ratings.IsFailure)
        {
            return Result.Failure<SeasonSync>(ratings.Error);
        }

        // 取り込んだチームも、保存の前に見つかる（3-1 のポートの約束）
        ForecastUpdate? forecast = null;
        EvaluationUpdate? evaluation = null;
        if (await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken) is not null)
        {
            var updated = await updateForecast.StageAsync(cancellationToken);
            if (updated.IsFailure)
            {
                return Result.Failure<SeasonSync>(updated.Error);
            }

            var evaluated = await evaluateMatches.StageAsync(cancellationToken);
            if (evaluated.IsFailure)
            {
                return Result.Failure<SeasonSync>(evaluated.Error);
            }

            forecast = updated.Value;
            evaluation = evaluated.Value;
        }

        if (import.Outcome == StageOutcome.Changed
            || ratings.Value.Outcome == StageOutcome.Changed
            || forecast?.Outcome == StageOutcome.Changed
            || evaluation?.Outcome == StageOutcome.Changed)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result.Success(new SeasonSync(import, ratings.Value, forecast, evaluation));
    }
}
