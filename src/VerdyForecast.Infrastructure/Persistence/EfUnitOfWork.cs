using VerdyForecast.Application.Ports;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// 1回のユースケースの書き込みを、1つのトランザクションで保存する（DbContext の SaveChanges の1回）。
/// 失敗したら何も保存されない。やり直しの仕組み（SqlServerSetup）と組み合わせるため、明示のトランザクションは使わない。
/// </summary>
internal sealed class EfUnitOfWork(VerdyForecastDbContext db) : IUnitOfWork
{
    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
