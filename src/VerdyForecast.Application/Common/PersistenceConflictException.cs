using System.Globalization;
using VerdyForecast.Domain.Common;

namespace VerdyForecast.Application.Common;

/// <summary>
/// 保存が、ほかの操作と同時の変更とぶつかった（同時の書き込みを見つける列の違反、変えようとした行か消そうとした行がもうないとき
/// （表を問わない）、名前を挙げた一意の索引・主キー・外部キーの違反。作業指示書の「4-1b の方針で決めたこと」と「4-1b-2 で決めたこと」）。
/// Infrastructure が保存のときに投げ、5-4 の共通の例外ハンドラーが、409 と
/// <see cref="Error"/> の Code と文に直す。内側の例外（SQL Server のエラーの文。重複したキーの値が入る）は持たず、
/// Code とエラー番号だけを持つ（脅威モデルの T26）。
/// </summary>
public sealed class PersistenceConflictException : Exception
{
    public PersistenceConflictException(DomainError error, int? sqlErrorNumber)
        : base(MessageFor(error, sqlErrorNumber))
    {
        Error = error;
        SqlErrorNumber = sqlErrorNumber;
    }

    /// <summary>応答に返すエラー（409）。</summary>
    public DomainError Error { get; }

    /// <summary>
    /// SQL Server のエラー番号（一意の違反なら 2601 か 2627、外部キーの違反なら 547）。同時の書き込みを見つける列の違反か、
    /// 変えようとした行か消そうとした行がもうないとき（DbUpdateConcurrencyException）は null。
    /// </summary>
    public int? SqlErrorNumber { get; }

    private static string MessageFor(DomainError error, int? sqlErrorNumber)
    {
        ArgumentNullException.ThrowIfNull(error);
        return $"保存が、ほかの操作と同時の変更とぶつかりました（{error.Code}、SQL のエラー番号: {sqlErrorNumber?.ToString(CultureInfo.InvariantCulture) ?? "なし"}）。";
    }
}
