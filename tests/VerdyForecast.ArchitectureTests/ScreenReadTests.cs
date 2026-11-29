using System.Text.RegularExpressions;
using ArchUnitNET.Fluent.Conditions;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.xUnitV3;
using VerdyForecast.Application.Ports;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using static VerdyForecast.ArchitectureTests.ProjectArchitecture;
using GenericParameter = ArchUnitNET.Domain.GenericParameter;
using IType = ArchUnitNET.Domain.IType;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// 画面 S1（次の試合）と S2（自分の予想）の取得は、モデルの出力（予想、Elo、期待得点）を読まず、書き込みもしない（脅威モデルの T11。3-2b-2）。
/// モデルの予想を見せるのは「モデルの予想を見る」操作だけで、そのときに見せた日時を記録する。
/// 禁止するものを並べるのではなく、使ってよいものだけを並べる（あとで足すユースケースやポートも、ここに書かない限り使えない。
/// 見る操作のユースケースを通して、間接にモデルの出力を返したり、保存したりすることもできない）。
/// </summary>
public class ScreenReadTests
{
    // S2 の取得は、見る操作と同じ名前空間にあるので、型の名前で選ぶ（async のメソッドの中身は、コンパイラーが作る入れ子の型に入る）
    private const string MyPredictionReadPattern =
        @"^VerdyForecast\.Application\.Predictions\.(GetMyPrediction|MyPredictionView|MyPredictionDetails)([+/].*)?$";

    // 使ってよい、このアプリの名前空間（モデルの出力の Forecasting、Ratings、Evaluation と、ほかのユースケースは入れない）
    private static readonly string[] _allowedNamespaces =
    [
        "VerdyForecast.Domain.Common",
        "VerdyForecast.Domain.Matches",
        "VerdyForecast.Domain.Teams",
        "VerdyForecast.Domain.Predictions",
        "VerdyForecast.Application.Common",
        "VerdyForecast.Application.Home",
    ];

    // 使ってよいポート（読むだけのもの。IUnitOfWork や、モデルの予想、バージョン、レーティング、答え合わせのポートは入れない）
    private static readonly string[] _allowedPorts =
    [
        typeof(IMatchRepository).FullName!,
        typeof(ITeamRepository).FullName!,
        typeof(IMyPredictionRepository).FullName!,
    ];

    [Fact]
    public void NextMatchAndMyPredictionReads_DependOnlyOnAllowedTypes() =>
        ScreenReads()
            .Should()
            .FollowCustomCondition(DependsOnlyOnAllowedTypes, "このアプリの型は、使ってよいものだけに依存する")
            .Because("モデルの予想は「モデルの予想を見る」操作でだけ見せて、そのときに見せた日時を記録する（画面の取得では見せず、書き込みもしない。T11）")
            .Check(Architecture);

    [Fact]
    public void ScreenReadRule_CoversBothReads()
    {
        // 名前を変えたときに、上のルールが黙って何も確かめなくならないように
        var covered = ScreenReads().GetObjects(Architecture).Select(type => type.Name).ToList();

        Assert.Contains("GetNextMatch", covered);
        Assert.Contains("NextMatchView", covered);
        Assert.Contains("GetMyPrediction", covered);
        Assert.Contains("MyPredictionView", covered);
        Assert.Contains("MyPredictionDetails", covered);
    }

    private static GivenTypesConjunction ScreenReads() =>
        Types().That().ResideInNamespaceOrBelow("VerdyForecast.Application.Home")
            .Or().HaveFullNameMatching(MyPredictionReadPattern);

    private static ConditionResult DependsOnlyOnAllowedTypes(IType type)
    {
        var notAllowed = type.Dependencies
            .Select(dependency => dependency.Target)
            .Where(target => target is not GenericParameter && IsOurs(target) && !IsAllowed(target))
            .Select(target => target.FullName)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        return new ConditionResult(type, notAllowed.Count == 0, "使ってよいもの以外に依存している: " + string.Join(", ", notAllowed));
    }

    // .NET の標準ライブラリや、コンパイラーが作る型は対象にしない（外部ライブラリは ExternalDependencyTests で確かめている）
    private static bool IsOurs(IType target)
    {
        var ns = target.Namespace.FullName;
        return ns == "VerdyForecast" || ns.StartsWith("VerdyForecast.", StringComparison.Ordinal);
    }

    private static bool IsAllowed(IType target) =>
        _allowedNamespaces.Contains(target.Namespace.FullName)
        || _allowedPorts.Contains(target.FullName)
        || Regex.IsMatch(target.FullName, MyPredictionReadPattern);
}
