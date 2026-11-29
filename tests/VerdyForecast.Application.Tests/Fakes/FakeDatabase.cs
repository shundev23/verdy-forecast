using VerdyForecast.Application.Ports;

namespace VerdyForecast.Application.Tests.Fakes;

/// <summary>
/// テスト用の、メモリーの中の DB。リポジトリのフェイクは、足したものをすぐに一覧に入れて、検索でも返す
/// （同じユースケースで足した保存前のものも返す。3-1 のポートの約束）。
/// 足す・消すの数と、保存（<see cref="IUnitOfWork.SaveChangesAsync"/>）の回数を数えて、
/// ユースケースが変更のあとに1回だけ保存したこと、失敗したときに何も保存していないことを確かめる。
/// </summary>
internal sealed class FakeDatabase : IUnitOfWork
{
    /// <summary>保存した回数。</summary>
    public int SaveCount { get; private set; }

    /// <summary>最後の保存のあとに、足したり消したりした数（監査ログの記録も含む）。</summary>
    public int UnsavedChanges { get; private set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        SaveCount++;
        UnsavedChanges = 0;
        return Task.CompletedTask;
    }

    internal void RecordChange() => UnsavedChanges++;

    /// <summary>数え直す（テストの準備で保存したあと、確かめたい処理の前に呼ぶ）。</summary>
    internal void ResetCounts()
    {
        SaveCount = 0;
        UnsavedChanges = 0;
    }
}
