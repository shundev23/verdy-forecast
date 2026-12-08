using VerdyForecast.Application.Ports;

namespace VerdyForecast.Application.Tests.Fakes;

/// <summary>
/// 学習用のスナップショットの保存のフェイク。すぐに保存されるポートなので <see cref="FakeDatabase"/> を使わない
/// （本物の実装と同じく、取り消された CancellationToken を受け取ったら例外を出す）。
/// </summary>
internal sealed class FakeSnapshotStore : ISnapshotStore
{
    /// <summary>保存したスナップショット（保存した順）。</summary>
    public List<Snapshot> Saved { get; } = [];

    public Task<SnapshotRecord> SaveAsync(Snapshot snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Saved.Add(snapshot);
        return Task.FromResult(new SnapshotRecord("fake-" + Saved.Count, snapshot.CreatedAt, [new SnapshotFile("snapshots/fake/matches.csv", "0000", snapshot.Matches.Count)]));
    }
}
