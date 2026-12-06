using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

// テストの実行ごとに、SQL Server のコンテナを1つだけ起動する
[assembly: AssemblyFixture(typeof(SqlServerContainer))]

// DB の作成とマイグレーションを同時に走らせないため、テストは1つずつ順に動かす（作業指示書の「4-1 の方針で決めたこと」）
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

/// <summary>
/// 結合テストの SQL Server（Testcontainers）。Docker が要る（起動するのは自分。testing.md）。
/// SQL Server 2022 の Developer 版で、開発とテストだけに使える（使用許諾への同意は、Testcontainers が起動のたびに付ける。
/// 4-1 の方針で、条件を確かめて自分が了承）。
/// </summary>
public sealed class SqlServerContainer : IAsyncLifetime
{
    /// <summary>
    /// コンテナのイメージ。版は CU のタグで固定する（脅威モデルの T30。上げるときは、評価手順書の月1回の確認で）。
    /// いちばん新しい CU の中の、いちばん新しい GDR（セキュリティの修正）のタグを使う（GDR がなければ CU のタグ。ふつうは 2022-latest と同じイメージ）。
    /// MCR からは、タグもイメージも消えることがある（Microsoft が Linux 版の CU28 を取り下げ、2026-12-05 に消えた。testing.md）。
    /// </summary>
    public const string Image = "mcr.microsoft.com/mssql/server:2022-CU27-GDR2-ubuntu-22.04";

    // 起動の待ちの上限（Testcontainers の既定は1時間なので、固まったときに CI の時間を使い切らないように）
    private static readonly TimeSpan _startupTimeout = TimeSpan.FromMinutes(5);

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image).WithPassword(CreatePassword()).Build();

    public async ValueTask InitializeAsync()
    {
        using var timeout = new CancellationTokenSource(_startupTimeout);
        await _container.StartAsync(timeout.Token);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>指定した名前の DB への接続文字列（DB は、まだなければ、マイグレーションを当てるときに作られる）。テストの出力やログに出さない。</summary>
    public string ConnectionStringFor(string database) =>
        new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = database }.ConnectionString;

    // SA のパスワードは、コードに書かずに実行のたびに作る（SQL Server の決まり: 8文字以上で、大文字・小文字・数字・記号のうち3種類以上）
    private static string CreatePassword() => "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
}
