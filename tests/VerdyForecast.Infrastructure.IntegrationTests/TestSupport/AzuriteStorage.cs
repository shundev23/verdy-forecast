using Azure.Storage.Blobs;
using Testcontainers.Azurite;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Storage;

// テストの実行ごとに、Azurite（Blob Storage のエミュレーター）のコンテナを1つだけ起動する
[assembly: AssemblyFixture(typeof(AzuriteStorage))]

namespace VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

/// <summary>
/// 結合テストの Blob Storage（Testcontainers の Azurite。作業指示書 4-2a、4-2b）。Docker が要る。中身はメモリーに置き、コンテナを消すと消える。
/// 使い方のデータ（テレメトリー）は送らない（--disableTelemetry。4-2a で自分が決定）。原本のコンテナ（raw）とスナップショットのコンテナ
/// （snapshots）は、起動したときに作る（アプリはコンテナを作らない。本番は Bicep で作る）。テストクラスどうしは、原本は取得元の名前と取得の ID で、
/// スナップショットは書き出した日時（クラスごとに違う年）で、重ならない名前を使う。
/// </summary>
public sealed class AzuriteStorage : IAsyncLifetime
{
    /// <summary>コンテナのイメージ。版で固定する（脅威モデルの T30。上げるときは、評価手順書の月1回の確認で）。</summary>
    public const string Image = "mcr.microsoft.com/azure-storage/azurite:3.38.0";

    // 起動の待ちの上限（SqlServerContainer と同じ）
    private static readonly TimeSpan _startupTimeout = TimeSpan.FromMinutes(5);

    private readonly AzuriteContainer _container = new AzuriteBuilder(Image)
        .WithInMemoryPersistence()
        .WithCommand("--disableTelemetry")
        .Build();

    private BlobServiceClient? _client;

    /// <summary>Azurite の Blob のクライアント（共有キーでつなぐ。テストだけで使い、本番は資格情報でつなぐ）。</summary>
    public BlobServiceClient Client => _client ?? throw new InvalidOperationException("Azurite の起動の前です。");

    /// <summary>原本のコンテナ。</summary>
    public BlobContainerClient RawContainer => Client.GetBlobContainerClient(BlobRawDataStore.ContainerName);

    /// <summary>スナップショットのコンテナ。</summary>
    public BlobContainerClient SnapshotContainer => Client.GetBlobContainerClient(BlobSnapshotStore.ContainerName);

    public async ValueTask InitializeAsync()
    {
        using var timeout = new CancellationTokenSource(_startupTimeout);
        await _container.StartAsync(timeout.Token);
        _client = new BlobServiceClient(_container.GetConnectionString());
        await RawContainer.CreateIfNotExistsAsync(cancellationToken: timeout.Token);
        await SnapshotContainer.CreateIfNotExistsAsync(cancellationToken: timeout.Token);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
