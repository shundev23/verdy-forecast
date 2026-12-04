using ArchUnitNET.Domain.Dependencies;
using ArchUnitNET.Fluent.Conditions;
using ArchUnitNET.xUnitV3;
using static VerdyForecast.ArchitectureTests.ProjectArchitecture;
using IType = ArchUnitNET.Domain.IType;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// Infrastructure の DB の使い方（作業指示書の「4-1 の方針で決めたこと」）。
/// ArchUnitNET の流れるような書き方（NotCallAny など）は、読み込んだアセンブリの外のメソッド（EF Core など）を選べず、違反があっても通ってしまうので、
/// SystemClockTests と同じく、呼び出し先の完全な名前で判定する。dotnet ef が作るマイグレーションも対象にする（今の生成コードは当たらない。
/// マイグレーションで定数の SQL を流す migrationBuilder.Sql は、禁止の名前に当たらない）。
/// </summary>
public class InfrastructureSqlTests
{
    // 呼び出し先の完全な名前（戻り値の型 名前空間.型::メソッド(引数)）に含まれていたら違反
    private static readonly (string Pattern, string Reason)[] _forbiddenCalls =
    [
        // 文字列を組み立てた SQL を、パラメーターにせずに流せるもの（T08、A05）。FromSqlRaw、ExecuteSqlRaw(Async)、SqlQueryRaw、
        // 型を問わない CommandText の設定（DbCommand、IDbCommand、DbBatchCommand）、SqlCommand と SqlBatchCommand の作成
        ("SqlRaw", "生の SQL"),
        ("::SqlQueryRaw", "生の SQL"),
        ("::set_CommandText(", "生の SQL"),
        ("Microsoft.Data.SqlClient.SqlCommand::.ctor(", "生の SQL"),
        ("Microsoft.Data.SqlClient.SqlBatchCommand::.ctor(", "生の SQL"),

        // エンティティの値とコマンドのパラメーターが、例外とログに出る（メモの本文やモデルの予想の中身が漏れる。T26、T11）
        ("::EnableSensitiveDataLogging(", "値をログに出す設定"),

        // SaveChanges を待たずにすぐ実行され、IUnitOfWork のトランザクションにも入らない（ポートの約束「保存するまで残らない」を破る）。
        // ExecuteSql は、補間の版（ExecuteSql、ExecuteSqlAsync、ExecuteSqlInterpolated）も含む
        ("::ExecuteDelete", "すぐに実行される削除"),
        ("::ExecuteUpdate", "すぐに実行される更新"),
        ("::ExecuteSql", "すぐに実行される SQL"),
    ];

    [Fact]
    public void Infrastructure_DoesNotUseRawSqlSensitiveLoggingOrImmediateChanges() =>
        TypesIn(InfrastructureAssembly).Should()
            .FollowCustomCondition(DoesNotCallForbiddenMembers, "生の SQL、値をログに出す設定、すぐに実行される削除・更新・SQL を使わない")
            .Because("SQL は EF Core の LINQ で作り、保存は IUnitOfWork の1回にまとめ、私的な値をログに出さない")
            .Check(Architecture);

    private static ConditionResult DoesNotCallForbiddenMembers(IType type)
    {
        var calls = type.Dependencies
            .OfType<MethodCallDependency>()
            .Select(call => call.TargetMember.FullName)
            .SelectMany(member => _forbiddenCalls
                .Where(forbidden => member.Contains(forbidden.Pattern, StringComparison.Ordinal))
                .Select(forbidden => forbidden.Reason + ": " + member))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        return new ConditionResult(type, calls.Count == 0, "使ってはいけないものを呼んでいる: " + string.Join(", ", calls));
    }
}
