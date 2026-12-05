using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// 1回のユースケースの書き込みを、1つのトランザクションで保存する（DbContext の SaveChanges の1回）。
/// 失敗したら何も保存されない。やり直しの仕組み（SqlServerSetup）と組み合わせるため、明示のトランザクションは使わない。
/// ほかの操作と同時の変更とぶつかったときは、<see cref="PersistenceConflictException"/>（409）にする（作業指示書の「4-1b の方針で決めたこと」）。
/// </summary>
internal sealed partial class EfUnitOfWork(VerdyForecastDbContext db) : IUnitOfWork
{
    // SQL Server のエラー番号: 一意の索引の違反と、一意の制約（主キー）の違反
    private const int DuplicateKeyInUniqueIndex = 2601;
    private const int DuplicateKeyInUniqueConstraint = 2627;

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // 同時の書き込みを見つける列（rowversion）が、読んだあとに変わっていた。または、変えようとした行か消そうとした行がもうない（表を問わない）
            throw new PersistenceConflictException(ApplicationErrors.ChangeConflict, sqlErrorNumber: null);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException sql && ConflictFor(sql) is { } error)
        {
            // 内側の例外（SQL Server の文。重複したキーの値が入る）は渡さない（脅威モデルの T26）
            throw new PersistenceConflictException(error, sql.Number);
        }
    }

    // 違反した制約の名前は、SQL Server のエラーの文から取り出す（SqlException に、名前を持つ項目がないため）。文の中では、制約の名前が、
    // 重複したキーの値（入力の文字）より前に出るので、最初に見つかった名前を使う。名前が ConflictConstraints にないときは変えない。
    // 接続の言語が、名前を一重引用符で囲む言語であることを前提にする（Azure SQL と開発のコンテナの既定の us_english。日本語も同じ。
    // ドイツ語やフランス語などでは名前を取り出せず、500 になる）。アプリは言語を変えない
    private static DomainError? ConflictFor(SqlException exception)
    {
        if (exception.Number is not (DuplicateKeyInUniqueIndex or DuplicateKeyInUniqueConstraint))
        {
            return null;
        }

        var name = ConstraintName().Match(exception.Errors[0].Message);
        return name.Success && ConflictConstraints.Errors.TryGetValue(name.Groups["name"].Value, out var error) ? error : null;
    }

    // 主キー（PK_）と索引（IX_）の名前。表の名前（'dbo.Players' など）には当たらない
    [GeneratedRegex("'(?<name>(?:PK|IX)_[^']*)'", RegexOptions.CultureInvariant)]
    private static partial Regex ConstraintName();
}
