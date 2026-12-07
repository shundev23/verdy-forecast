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
/// ほかの操作と同時の変更とぶつかったときは、<see cref="PersistenceConflictException"/>（409）にする（作業指示書の「4-1b の方針で決めたこと」
/// 「4-1b-2 で決めたこと」「4-1c で決めたこと」。ぶつかったとみなす制約は <see cref="ConflictConstraints"/>）。
/// </summary>
internal sealed partial class EfUnitOfWork(VerdyForecastDbContext db) : IUnitOfWork
{
    // SQL Server のエラー番号: 一意の索引の違反と、一意の制約（主キー）の違反と、制約（外部キー、CHECK）の違反
    private const int DuplicateKeyInUniqueIndex = 2601;
    private const int DuplicateKeyInUniqueConstraint = 2627;
    private const int ConstraintViolation = 547;

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // 同時の書き込みを見つける列（rowversion）が、読んだあとに変わっていた。または、変えようとした行か消そうとした行がもうない
            // （表を問わない。rowversion のないレビューの子の表でも、片方が消した行をもう片方が変えると、ここに来る）
            throw new PersistenceConflictException(ApplicationErrors.ChangeConflict, sqlErrorNumber: null);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException sql && ConflictFor(sql) is { } error)
        {
            // 内側の例外（SQL Server の文。重複したキーの値が入る）は渡さない（脅威モデルの T26）
            throw new PersistenceConflictException(error, sql.Number);
        }
    }

    // 違反した制約の名前は、SQL Server のエラーの文から取り出す（SqlException に、名前を持つ項目がないため）。文の中では、制約の名前が、
    // 重複したキーの値（入力の文字）と、DB と表の名前より前に出るので、最初に見つかった名前を使う。名前が ConflictConstraints にないときは変えない。
    // 一意の違反（2601、2627）と制約の違反（547）では、名前の囲み方が違う（一重引用符と二重引用符）ので、番号ごとに、取り出し方と名前の一覧を分ける。
    // 接続の言語が、us_english と同じ囲み方をする言語であることを前提にする（Azure SQL と開発のコンテナの既定の us_english。日本語も同じ。
    // 結合テストの UnitOfWorkTests で、SQL Server の文の形を確かめる。ほかの言語では名前を取り出せず、500 になることがある）。アプリは言語を変えない
    private static DomainError? ConflictFor(SqlException exception) =>
        exception.Number switch
        {
            DuplicateKeyInUniqueIndex or DuplicateKeyInUniqueConstraint => ErrorFor(exception, UniqueConstraintName(), ConflictConstraints.UniqueErrors),
            ConstraintViolation => ErrorFor(exception, ForeignKeyName(), ConflictConstraints.ForeignKeyErrors),
            _ => null,
        };

    private static DomainError? ErrorFor(SqlException exception, Regex constraintName, IReadOnlyDictionary<string, DomainError> errors)
    {
        var name = constraintName.Match(exception.Errors[0].Message);
        return name.Success && errors.TryGetValue(name.Groups["name"].Value, out var error) ? error : null;
    }

    // 主キー（PK_）と索引（IX_）の名前（一重引用符で囲む）。表の名前（'dbo.Players' など）には当たらない
    [GeneratedRegex("'(?<name>(?:PK|IX)_[^']*)'", RegexOptions.CultureInvariant)]
    private static partial Regex UniqueConstraintName();

    // 外部キー（FK_）の名前（二重引用符で囲む）。CHECK（CK_）の名前と、DB と表の名前（"dbo.PlayerRatings" など）には当たらないので、
    // CHECK の違反は 500 のまま
    [GeneratedRegex("\"(?<name>FK_[^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex ForeignKeyName();
}
