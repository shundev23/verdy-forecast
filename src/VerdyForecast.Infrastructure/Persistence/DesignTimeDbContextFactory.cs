using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// マイグレーションを作るときに、dotnet ef が使う DbContext の作り方（作業指示書の「4-1 の方針で決めたこと」）。
/// 設定を読まず、接続文字列も持たない（マイグレーションを作るときは DB につながない。アプリの起動コードや設定を読み込まないように、
/// dotnet ef は --project と --startup-project の両方にこのプロジェクトを指定する。testing.md）。マイグレーションを DB に当てるのは、
/// 結合テスト、パイプライン（8-3）、開発用のローカルの DB（4-5 の手順で自分が当てる）だけ。
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<VerdyForecastDbContext>
{
    public VerdyForecastDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<VerdyForecastDbContext>().UseSqlServer().Options);
}
