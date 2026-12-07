using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Repositories;

/// <summary>
/// 試合ごとのレーティングの変化の保存と取得（3-1 のポートの約束）。置き換えたあとの一覧は、保存の前でも新しい行だけを返す。
/// 置き換えは、そのバージョンの行を読み込んでから、変更の追跡の中の行を消して、新しい行を足す（同じキーの「消して足す」は、
/// EF Core が変わった列だけの UPDATE にまとめ、同じ値なら何も送らない）。消す行は、問い合わせの結果ではなく変更の追跡の中から取る
/// （同じスコープで2回置き換えると、問い合わせの結果には、前の置き換えで消した行が入っていて、足した行と取り違えるため）。
/// </summary>
internal sealed class TeamRatingRepository(VerdyForecastDbContext db) : ITeamRatingRepository
{
    // 反映した順（試合のキックオフの順で、同じなら試合の ID の順）
    public async Task<IReadOnlyList<RatingChange>> ListAsync(Name modelVersionName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modelVersionName);
        var rows = await LoadAsync(modelVersionName, cancellationToken);
        return [.. rows.OrderBy(r => r.Kickoff.Utc).ThenBy(r => r.MatchId.Value).Select(ToDomain)];
    }

    public async Task ReplaceAllAsync(Name modelVersionName, IReadOnlyList<RatingChange> changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modelVersionName);
        ArgumentNullException.ThrowIfNull(changes);

        // null の変化（プログラムの誤り）は、変更の追跡を変える前に断る
        if (changes.Any(change => change is null))
        {
            throw new ArgumentException("null の変化が入っています。", nameof(changes));
        }

        TeamRatingRow[] rows = [.. changes.Select(change => ToRow(modelVersionName, change))];
        db.TeamRatings.RemoveRange(await LoadAsync(modelVersionName, cancellationToken));
        await db.TeamRatings.AddRangeAsync(rows, cancellationToken);
    }

    // そのバージョンの行を DB から読み込んでから、変更の追跡の中（足したものを含み、消したものを含まない）から返す
    private async Task<List<TeamRatingRow>> LoadAsync(Name modelVersionName, CancellationToken cancellationToken)
    {
        await db.TeamRatings.Where(r => r.ModelVersionName == modelVersionName).LoadAsync(cancellationToken);
        return [.. db.TeamRatings.Local.Where(r => r.ModelVersionName == modelVersionName)];
    }

    private static TeamRatingRow ToRow(Name modelVersionName, RatingChange change) => new()
    {
        ModelVersionName = modelVersionName,
        MatchId = change.MatchId,
        Kickoff = change.Kickoff,
        HomeTeamId = change.Home.TeamId,
        HomeBefore = change.Home.Before,
        HomeAfter = change.Home.After,
        AwayTeamId = change.Away.TeamId,
        AwayBefore = change.Away.Before,
        AwayAfter = change.Away.After,
    };

    private static RatingChange ToDomain(TeamRatingRow row) =>
        new(
            row.MatchId,
            row.Kickoff,
            new TeamRatingChange(row.HomeTeamId, row.HomeBefore, row.HomeAfter),
            new TeamRatingChange(row.AwayTeamId, row.AwayBefore, row.AwayAfter));
}
