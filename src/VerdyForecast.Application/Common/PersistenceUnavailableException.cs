using System.Globalization;
using VerdyForecast.Domain.Common;

namespace VerdyForecast.Application.Common;

/// <summary>
/// DB が使えない（一時的なエラーのやり直しを使い切った、DB に接続できない、接続が切れた、DB が応答しない。作業指示書の
/// 「4-1b の方針で決めたこと」）。
/// Infrastructure の実行戦略が、問い合わせと保存のときに投げ、5-4 の共通の例外ハンドラーが、503 と <see cref="Error"/> の文に直す。
/// 内側の例外は持たず、エラー番号だけを持つ（脅威モデルの T26）。
/// </summary>
public sealed class PersistenceUnavailableException : Exception
{
    public PersistenceUnavailableException(int? sqlErrorNumber)
        : base(MessageFor(sqlErrorNumber)) => SqlErrorNumber = sqlErrorNumber;

    /// <summary>応答に返すエラー（503）。</summary>
    public DomainError Error { get; } = ApplicationErrors.DatabaseUnavailable;

    /// <summary>
    /// SqlException の番号。SQL Server のエラー番号のほか、SqlClient が付ける番号もある（待ち時間切れは -2。DB につながらないときは
    /// ネットワークの番号で、OS によって違う）。失敗した例外かその内側（やり直しを使い切ったときは最後の失敗。保存なら
    /// DbUpdateException の内側）で最初に見つかった SqlException の番号で、SqlException がなければ null
    /// （例: SqlException ではない一時的なエラー（TimeoutException）で、やり直しを使い切ったとき）。
    /// </summary>
    public int? SqlErrorNumber { get; }

    private static string MessageFor(int? sqlErrorNumber) =>
        $"DB が使えません（{ApplicationErrors.DatabaseUnavailable.Code}、SQL のエラー番号: {sqlErrorNumber?.ToString(CultureInfo.InvariantCulture) ?? "なし"}）。";
}
