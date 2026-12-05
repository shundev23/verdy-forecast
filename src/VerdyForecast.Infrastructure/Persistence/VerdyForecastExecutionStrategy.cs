using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VerdyForecast.Application.Common;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// 問い合わせと保存の実行戦略。SQL Server の一時的なエラーをやり直し（回数と待ちの上限は <see cref="SqlServerSetup"/> が渡す）、
/// DB が使えないときは <see cref="PersistenceUnavailableException"/>（503）にする（作業指示書の「4-1b の方針で決めたこと」）。
/// 503 にするのは次の3つで、エラー番号の一覧は持たない。(2) と (3) は、EF Core が一時的なエラーとみなさない失敗（一覧にない番号と -2）を、
/// やり直さずに 503 にするためのもので、待つのは、ほぼ1回分の待ち時間（接続かコマンドの待ち時間）で済む（一覧にある番号はやり直し、
/// 使い切ったときだけ (1) になる）。
/// (1) やり直しを使い切ったとき。
/// (2) 接続が使えなくなった失敗（重大度20以上の SqlException。閉じたポート、セッションの KILL など）。保存のバッチの途中の失敗は、
/// EF Core が DbUpdateException で包むので、内側も見る。
/// (3) 包まれていない待ち時間切れ（-2。TCP の接続は受けるのに応答しない DB など）。接続を開くとき、問い合わせ、保存のトランザクションの
/// 開始とコミット（EF Core は包まず、SqlClient は接続の待ち時間で切る）で出る。問い合わせはデータのロックでは止まらない
/// （READ_COMMITTED_SNAPSHOT）ので、ほとんどは DB が応答しないときに起きる（ほかに、コマンドの待ち時間（既定の30秒）を超える問い合わせと、
/// マイグレーションのスキーマの変更を待つときにも起きうるが、このアプリでは起きにくい）。コミットの待ち時間切れでは、保存できたかは
/// 分からない（まれ。読み直せば分かる）。保存のコマンドの待ち時間切れは、DbUpdateException に包まれて出る。ロックの待ちでも起き、
/// DB が使えないとは限らないので、500 のままにする。
/// 取り消し（OperationCanceledException と、SqlClient が取り消したときの SqlException（番号0、重大度11））と、ほかの失敗（一意の違反など）は、
/// そのまま出す。HiLo の採番（10件に1回の NEXT VALUE FOR）は、EF Core がこの戦略の外で行うので変えない（ユースケースは足す前に読むので、
/// DB が止まっているか応答しなければ、先に読む処理で 503 になる）。
/// </summary>
internal sealed class VerdyForecastExecutionStrategy(ExecutionStrategyDependencies dependencies, int maxRetryCount, TimeSpan maxRetryDelay)
    : SqlServerRetryingExecutionStrategy(dependencies, maxRetryCount, maxRetryDelay, errorNumbersToAdd: null)
{
    // これ以上の重大度の SqlException は、接続が使えなくなったことを表す（サーバーが接続を切ったか、SqlClient がネットワークの失敗に付けた）
    private const byte ConnectionFailureClass = 20;

    // SqlClient の待ち時間切れのエラー番号
    private const int TimeoutExpired = -2;

    public override TResult Execute<TState, TResult>(
        TState state,
        Func<DbContext, TState, TResult> operation,
        Func<DbContext, TState, ExecutionResult<TResult>>? verifySucceeded)
    {
        try
        {
            return base.Execute(state, operation, verifySucceeded);
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            throw new PersistenceUnavailableException(SqlErrorNumberOf(exception));
        }
    }

    public override async Task<TResult> ExecuteAsync<TState, TResult>(
        TState state,
        Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
        Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.ExecuteAsync(state, operation, verifySucceeded, cancellationToken);
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            throw new PersistenceUnavailableException(SqlErrorNumberOf(exception));
        }
    }

    // CallOnWrappedException は、DbUpdateException の内側の例外を渡す（包まれていなければ、その例外を渡す）
    private static bool IsUnavailable(Exception exception) =>
        exception is RetryLimitExceededException or SqlException { Number: TimeoutExpired }
        || CallOnWrappedException(exception, inner => inner is SqlException { Class: >= ConnectionFailureClass });

    // 例外の中で最初に見つかった SqlException の番号（やり直しを使い切ったときは最後の失敗。保存なら DbUpdateException の内側）
    private static int? SqlErrorNumberOf(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql)
            {
                return sql.Number;
            }
        }

        return null;
    }
}
