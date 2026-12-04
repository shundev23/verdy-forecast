using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// 試合結果の取得を試した記録（FetchLogs）。記録を足すポート（IFetchLog）と読むだけのポート（IFetchLogReader）を、このクラスで実装する
/// （作業指示書 3-2d の 4-1 への申し送り）。取り込みの成否にかかわらず残すため、DI のスコープの DbContext とは別の DbContext を毎回作って、
/// すぐに保存する（リポジトリの保存待ちの変更を、一緒に保存しない）。
/// </summary>
internal sealed class FetchLog(IDbContextFactory<VerdyForecastDbContext> contexts) : IFetchLog
{
    public async Task RecordAsync(FetchAttempt attempt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.FetchLogs.AddAsync(
            new FetchLogRow { Source = attempt.Source, AttemptedAt = attempt.AttemptedAt, ErrorCode = attempt.ErrorCode },
            cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<FetchAttempt?> FindLastSuccessAsync(string source, CancellationToken cancellationToken) =>
        FindLastAsync(source, successOnly: true, cancellationToken);

    public Task<FetchAttempt?> FindLastAttemptAsync(string source, CancellationToken cancellationToken) =>
        FindLastAsync(source, successOnly: false, cancellationToken);

    // 足した順ではなく、試した日時で選ぶ。試した日時が同じなら、あとから足したほう
    private async Task<FetchAttempt?> FindLastAsync(string source, bool successOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = db.FetchLogs.AsNoTracking().Where(r => r.Source == source);
        if (successOnly)
        {
            rows = rows.Where(r => r.ErrorCode == null);
        }

        return await rows
            .OrderByDescending(r => r.AttemptedAt)
            .ThenByDescending(r => r.Id)
            .Select(r => new FetchAttempt(r.Source, r.AttemptedAt, r.ErrorCode))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
