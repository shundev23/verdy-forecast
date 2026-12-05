using Microsoft.EntityFrameworkCore;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>SQL Server（本番は Azure SQL の無料枠、テストは Testcontainers のコンテナ）への接続の設定（作業指示書 4-1）。</summary>
internal static class SqlServerSetup
{
    /// <summary>
    /// 1文字も違わないときだけ同じとみなす照合順序（大文字と小文字、全角と半角を区別する）。取得元の ID など、序数で比べる列に使う。
    /// ただし SQL Server の = は、どの照合順序でも末尾の空白を無視して比べる（前後に空白のある取得元の ID は、4-3 で形式の誤りとして外す）。
    /// </summary>
    public const string BinaryCollation = "Latin1_General_100_BIN2";

    /// <summary>
    /// 一時的なエラーのときに、やり直す回数（作業指示書の「4-1 の方針で決めたこと」）。無料枠の DB は15分使わないと止まり、
    /// 止まったあとの最初の接続はエラー 40613 になる。再開には1分ほどかかるので、待ちの合計が2分ほどになるようにする。
    /// </summary>
    public const int MaxRetryCount = 8;

    /// <summary>やり直すまでの待ちの上限（間隔は、回数に合わせて長くなる）。</summary>
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 接続とやり直しを設定する。やり直しの仕組み（実行戦略）は、明示のトランザクションとは組み合わせられないので、
    /// 保存はいつも SaveChanges の1回で行う（IUnitOfWork）。実行戦略は、DB が使えないときに 503 の例外にするクラス
    /// （<see cref="VerdyForecastExecutionStrategy"/>）で、スコープの DbContext と工場の DbContext の両方に効く。
    /// </summary>
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseSqlServer(
            connectionString,
            sql => sql.ExecutionStrategy(dependencies => new VerdyForecastExecutionStrategy(dependencies, MaxRetryCount, MaxRetryDelay)));
}
