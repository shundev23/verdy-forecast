using ArchUnitNET.Domain.Dependencies;
using ArchUnitNET.Fluent.Conditions;
using ArchUnitNET.xUnitV3;
using static VerdyForecast.ArchitectureTests.ProjectArchitecture;
using IType = ArchUnitNET.Domain.IType;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// Infrastructure の Storage のつなぎ方（作業指示書 4-2a。security.md の A02、脅威モデルの T24）。本番はマネージド ID でつなぎ、
/// 共有キー、接続文字列、SAS を使わない（ストレージは共有キーでのアクセスを無効にするため）。Azure SDK はアセンブリの外なので、
/// InfrastructureSqlTests と同じく、呼び出し先の完全な名前で判定する。テストのプロジェクト（Azurite に共有キーでつなぐ）は対象外。
/// <list type="bullet">
/// <item>Azure.Storage のクライアント（名前が Client で終わる型。Blob の特殊なクライアントや、7 章のキューのクライアントも入る）は、
/// URI と資格情報を受け取るコンストラクターでだけ作る（許可リスト。接続文字列、共有キー、URI に SAS を入れる作り方を、型を問わずに止める）。</item>
/// <item>SAS を作る型とメソッド、接続文字列や設定からクライアントを登録する拡張メソッドを呼ばない（禁止リスト）。</item>
/// </list>
/// </summary>
public class InfrastructureStorageTests
{
    // 呼び出し先の完全な名前に含まれていたら違反
    private static readonly (string Pattern, string Reason)[] _forbiddenCalls =
    [
        ("Azure.Storage.StorageSharedKeyCredential::.ctor(", "共有キー"),
        ("Azure.AzureSasCredential::.ctor(", "SAS"),
        ("Azure.Storage.Sas.", "SAS"),
        ("::GenerateSasUri(", "SAS"),
        ("::GenerateUserDelegationSasUri(", "SAS"),
        ("::GetUserDelegationKey", "SAS"),
        ("Microsoft.Extensions.Azure.BlobClientBuilderExtensions::", "接続文字列や設定からの登録"),
    ];

    // クライアントのコンストラクターに許す引数の並びの始まり（URI と資格情報。あとに設定が続いてよい）
    private const string CredentialParameters = "::.ctor(System.Uri,Azure.Core.TokenCredential";

    // 本番のつなぎ方。これが見つからないなら、判定が呼び出しを読めていない
    private const string CredentialConstructor = "Azure.Storage.Blobs.BlobServiceClient" + CredentialParameters;

    [Fact]
    public void Infrastructure_DoesNotUseSharedKeyConnectionStringOrSas() =>
        TypesIn(InfrastructureAssembly).Should()
            .FollowCustomCondition(DoesNotCallForbiddenMembers, "共有キー、接続文字列、SAS で Storage につながない")
            .Because("本番の Storage は、マネージド ID の資格情報でつなぐ（共有キーでのアクセスは無効にする）")
            .Check(Architecture);

    [Fact]
    public void Infrastructure_ConnectsToBlobStorageWithACredential() =>
        // 許可リストの判定が、本物の呼び出しをクライアントのコンストラクターと見分けていることも確かめる
        Assert.Contains(
            TypesIn(InfrastructureAssembly).GetObjects(Architecture)
                .SelectMany(type => type.Dependencies.OfType<MethodCallDependency>())
                .Select(call => call.TargetMember.FullName),
            member => member.Contains(CredentialConstructor, StringComparison.Ordinal) && IsStorageClientConstructor(member));

    private static ConditionResult DoesNotCallForbiddenMembers(IType type)
    {
        var calls = type.Dependencies
            .OfType<MethodCallDependency>()
            .Select(call => call.TargetMember.FullName)
            .SelectMany(Violations)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        return new ConditionResult(type, calls.Count == 0, "使ってはいけないものを呼んでいる: " + string.Join(", ", calls));
    }

    private static IEnumerable<string> Violations(string member)
    {
        foreach (var (pattern, reason) in _forbiddenCalls)
        {
            if (member.Contains(pattern, StringComparison.Ordinal))
            {
                yield return reason + ": " + member;
            }
        }

        if (IsStorageClientConstructor(member) && !member.Contains(CredentialParameters, StringComparison.Ordinal))
        {
            yield return "URI と資格情報のほかの作り方（接続文字列、共有キー、URI の中の SAS）: " + member;
        }
    }

    // Azure.Storage の中の、名前が Client で終わる型のコンストラクター（完全な名前は「戻り値の型 型::.ctor(引数)」）
    private static bool IsStorageClientConstructor(string member)
    {
        var constructor = member.IndexOf("::.ctor(", StringComparison.Ordinal);
        if (constructor < 0)
        {
            return false;
        }

        var typeName = member[(member.LastIndexOf(' ', constructor) + 1)..constructor];
        return typeName.StartsWith("Azure.Storage.", StringComparison.Ordinal) && typeName.EndsWith("Client", StringComparison.Ordinal);
    }
}
