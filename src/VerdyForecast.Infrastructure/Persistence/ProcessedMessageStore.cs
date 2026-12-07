using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// 処理済みのメッセージの記録（ProcessedMessages。脅威モデルの T21）。記録は、その処理の書き込みと一緒に IUnitOfWork の保存で入る
/// （処理の書き込みの保存が失敗したら、記録も残らない）。同じメッセージを同時に2回処理したときは、あとの保存が主キーの違反で失敗して巻き戻る。
/// この記録の主キーが最初にぶつかれば、<see cref="EfUnitOfWork"/> が 409（<see cref="PersistenceConflictException"/>）にする。処理の書き込みが
/// 先にぶつかると（答え合わせの行。EF Core は、つながりのない表の文を表の名前の順に送る）、500 のまま出る（作業指示書の「4-1c で決めたこと」の④）。
/// どちらでも、失敗した側は、キューから再び届いて、処理済みとして扱われる。
/// </summary>
internal sealed class ProcessedMessageStore(VerdyForecastDbContext db) : IProcessedMessageStore
{
    // 保存した記録だけを見る（変更の追跡の中の、保存前の記録は「処理済み」にしない。ポートの約束と、偽物の実装と同じ）
    public Task<bool> IsProcessedAsync(Guid messageId, CancellationToken cancellationToken) =>
        db.ProcessedMessages.AsNoTracking().AnyAsync(r => r.MessageId == messageId, cancellationToken);

    public async Task MarkProcessedAsync(Guid messageId, DateTimeOffset processedAt, CancellationToken cancellationToken) =>
        await db.ProcessedMessages.AddAsync(new ProcessedMessageRow { MessageId = messageId, ProcessedAt = processedAt }, cancellationToken);
}
