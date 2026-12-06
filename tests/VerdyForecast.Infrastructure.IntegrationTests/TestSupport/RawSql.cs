using Microsoft.Data.SqlClient;

namespace VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

/// <summary>
/// テストから SQL を直接流す（Domain を通すと作れない行を入れて、DB の制約が断ることを確かめるため。本物の SqlException を作るためにも使う。
/// 生の SQL を禁じる依存ルールのテストは、Infrastructure だけが対象で、テストのプロジェクトは対象外）。SQL の文は、テストの中の決まった
/// 文字列だけで作り、値はパラメーターで渡す。
/// </summary>
internal static class RawSql
{
    /// <summary>SQL Server のエラー番号: 制約の違反（CHECK、外部キー）。</summary>
    public const int ConstraintViolation = 547;

    /// <summary>SQL Server のエラー番号: 一意の索引の違反。</summary>
    public const int DuplicateKeyInUniqueIndex = 2601;

    /// <summary>SQL Server のエラー番号: 一意の制約（主キー）の違反。</summary>
    public const int DuplicateKeyInUniqueConstraint = 2627;

    /// <summary>SQL Server のエラー番号: 長すぎる値。</summary>
    public const int StringTruncated = 2628;

    /// <summary>SQL Server のエラー番号: RAISERROR に文をそのまま渡したとき。</summary>
    public const int RaisedError = 50000;

    /// <summary>SqlClient のエラー番号: 待ち時間切れ。</summary>
    public const int TimeoutExpired = -2;

    /// <summary>SqlClient のエラー番号: コマンドの取り消し。</summary>
    public const int Canceled = 0;

    // SqlClient が待ち時間切れと取り消しに付ける重大度
    private const byte ClientErrorClass = 11;

    public static async Task ExecuteAsync(TestDatabase database, string sql, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// 列の名前と値の組で、1行を INSERT する（null は NULL）。列の名前は、テストの中の決まった文字列だけを渡す。
    /// </summary>
    public static Task InsertAsync(TestDatabase database, string table, IReadOnlyDictionary<string, object?> values)
    {
        var columns = values.Keys.ToList();
        var sql = $"INSERT INTO {table} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", columns.Select((_, i) => "@p" + i))})";
        return ExecuteAsync(database, sql, [.. columns.Select((column, i) => new SqlParameter("@p" + i, values[column] ?? DBNull.Value))]);
    }

    /// <summary>1つの値を返す SQL を流す（行がなければ null。値が NULL なら DBNull）。</summary>
    public static async Task<object?> ScalarAsync(TestDatabase database, string sql, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>表の、指定の試合の行の数（レビューの子の表に行があるか）。表の名前は、テストの中の決まった文字列だけを渡す。</summary>
    public static async Task<int> CountAsync(TestDatabase database, string table, int matchId) =>
        (int)(await ScalarAsync(database, $"SELECT COUNT(*) FROM {table} WHERE MatchId = @matchId", new SqlParameter("@matchId", matchId)))!;

    /// <summary>SQL が SqlException で断られることを確かめ、エラー番号を返す。</summary>
    public static async Task<int> RejectedAsync(Func<Task> execute) => (await Should.ThrowAsync<SqlException>(execute)).Number;

    /// <summary>
    /// 決まった重大度の本物の SqlException を、RAISERROR で作る（SqlException は、テストから作れないため。番号は <see cref="RaisedError"/>）。
    /// WITH LOG と、重大度19以上は、sysadmin（か ALTER TRACE）の権限が要る（テストのコンテナは sa でつなぐ）。重大度20以上では、サーバーが接続を切る。
    /// 使うテストの前提なので、番号と重大度もここで確かめる。
    /// </summary>
    public static async Task<SqlException> RaisedErrorAsync(TestDatabase database, int severity)
    {
        var exception = await Should.ThrowAsync<SqlException>(() =>
            ExecuteAsync(database, "RAISERROR(N'テストのエラー', @severity, 1) WITH LOG", new SqlParameter("@severity", severity)));
        (exception.Number, exception.Class).ShouldBe((RaisedError, (byte)severity));
        return exception;
    }

    /// <summary>コマンドの待ち時間切れ（<see cref="TimeoutExpired"/>、重大度11）の本物の SqlException を作る（待ち時間は1秒）。</summary>
    public static async Task<SqlException> TimedOutAsync(TestDatabase database)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new SqlCommand("WAITFOR DELAY '00:00:30'", connection) { CommandTimeout = 1 };
        var exception = await Should.ThrowAsync<SqlException>(() => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
        (exception.Number, exception.Class).ShouldBe((TimeoutExpired, ClientErrorClass));
        return exception;
    }

    /// <summary>
    /// SqlClient がコマンドを取り消したときの本物の SqlException（<see cref="Canceled"/>、重大度11）を作る（バッチを送ってから0.2秒後に取り消す）。
    /// </summary>
    public static async Task<SqlException> CanceledAsync(TestDatabase database)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new SqlCommand("WAITFOR DELAY '00:00:30'", connection);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // 送ってから取り消す（ExecuteNonQueryAsync は、戻る前にバッチを送り終える。送る前に取り消すと、SqlException ではなく、
        // 取り消し済みの Task か InvalidOperationException になる）
        var execution = command.ExecuteNonQueryAsync(cancellation.Token);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(200));
        var exception = await Should.ThrowAsync<SqlException>(() => execution);
        (exception.Number, exception.Class).ShouldBe((Canceled, ClientErrorClass));
        return exception;
    }
}
