using VerdyForecast.Application.Ports;

namespace VerdyForecast.Application.Tests.Fakes;

/// <summary>
/// 処理済みのメッセージの記録のフェイク。記録は IUnitOfWork で保存される約束なので、保存が終わったときだけ「処理済み」になり、
/// 保存に失敗したら捨てる（本番の DB の、トランザクションの巻き戻しと同じ）。
/// </summary>
internal sealed class FakeProcessedMessageStore : IProcessedMessageStore
{
    private readonly FakeDatabase _database;
    private readonly List<Guid> _pending = [];

    public FakeProcessedMessageStore(FakeDatabase database)
    {
        _database = database;
        database.WhenSaved(
            saved: () =>
            {
                Saved.UnionWith(_pending);
                _pending.Clear();
            },
            failed: _pending.Clear);
    }

    /// <summary>保存した処理済みのメッセージ。テストの準備で、処理済みのメッセージを入れるのにも使う。</summary>
    public HashSet<Guid> Saved { get; } = [];

    /// <summary>処理済みかを確かめた回数（メッセージの処理で、最初に読むもの。何かを読む前に止めたかを確かめるため）。</summary>
    public int IsProcessedCalls { get; private set; }

    public Task<bool> IsProcessedAsync(Guid messageId, CancellationToken cancellationToken)
    {
        IsProcessedCalls++;
        return Task.FromResult(Saved.Contains(messageId));
    }

    public Task MarkProcessedAsync(Guid messageId, DateTimeOffset processedAt, CancellationToken cancellationToken)
    {
        _pending.Add(messageId);
        _database.RecordChange();
        return Task.CompletedTask;
    }
}

/// <summary>試合後の処理のメッセージを送るフェイク。送ったメッセージと、送ったときの保存の回数を残す（保存してから送ったかを確かめるため）。</summary>
internal sealed class FakeEventPublisher(FakeDatabase database) : IEventPublisher
{
    /// <summary>送ったメッセージと、送ったときの保存の回数（送った順）。</summary>
    public List<(MatchEventMessage Message, int SaveCountAtPublish)> Published { get; } = [];

    /// <summary>送るときに出す例外（送るのに失敗したときを試す。null なら出さない）。出したら、送ったことにしない。</summary>
    public Exception? PublishException { get; set; }

    public Task PublishAsync(MatchEventMessage message, CancellationToken cancellationToken)
    {
        if (PublishException is not null)
        {
            throw PublishException;
        }

        Published.Add((message, database.SaveCount));
        return Task.CompletedTask;
    }
}
