using System.Reflection;
using System.Text.RegularExpressions;
using ArchUnitNET.Domain.Dependencies;
using ArchUnitNET.Fluent.Conditions;
using ArchUnitNET.xUnitV3;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using static VerdyForecast.ArchitectureTests.ProjectArchitecture;
using IType = ArchUnitNET.Domain.IType;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// src のすべての層のエラー（DomainError の値）の Code が、層をまたいでも重ならず、同じ形になっていること。
/// 画面と API は Code で処理を分けるため。エラーは、名前が Errors で終わるクラスのフィールドでだけ作る
/// （そうすれば、ここで全部を見つけられる）。Domain の中だけの確認は、Domain.Tests の DomainErrorCatalogTests。
/// </summary>
public partial class ErrorCodeTests
{
    private const string DomainErrorConstructor = "VerdyForecast.Domain.Common.DomainError::.ctor(";

    private static readonly DomainError[] _allErrors =
        [.. new[] { DomainAssembly, ApplicationAssembly, InfrastructureAssembly, ApiAssembly, FunctionsAssembly }.SelectMany(ErrorsIn)];

    [Fact]
    public void Errors_IncludeApplicationErrors()
    {
        // リフレクションで見つけられていないと、下のテストが何も確かめずに通ってしまうので、Application のエラーで確かめる
        // （Application にエラーのクラスを足したら、ここにも1つずつ足す）
        Assert.Contains(PortErrors.SourceUnavailable, _allErrors);
        Assert.Contains(ApplicationErrors.MatchNotFound, _allErrors);
    }

    [Fact]
    public void DomainErrors_AreCreatedOnlyInErrorsClasses() =>
        TypesIn(DomainAssembly, ApplicationAssembly, InfrastructureAssembly, ApiAssembly, FunctionsAssembly).Should()
            .FollowCustomCondition(CreatesDomainErrorOnlyInErrorsClass, "DomainError は、名前が Errors で終わるクラスでだけ作る")
            .WithoutRequiringPositiveResults()
            .Check(Architecture);

    [Fact]
    public void Codes_AreUniqueAcrossLayers() =>
        Assert.Empty(_allErrors.GroupBy(error => error.Code).Where(group => group.Count() > 1).Select(group => group.Key));

    [Fact]
    public void Codes_AreLowerCamelCaseWordsSeparatedByDots() =>
        Assert.Empty(_allErrors.Where(error => !CodeFormat().IsMatch(error.Code)).Select(error => error.Code));

    [Fact]
    public void Messages_AreSentencesEndingWithPeriod() =>
        Assert.Empty(_allErrors.Where(error => error.Message.Length < 2 || !error.Message.EndsWith('。')).Select(error => error.Code));

    // 公開していない static フィールドも含める（static の自動実装プロパティは、裏のフィールドとして見つかる）
    private static IEnumerable<DomainError> ErrorsIn(Assembly assembly) =>
        assembly.GetTypes()
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.FieldType == typeof(DomainError))
            .Select(field => (DomainError)field.GetValue(null)!);

    private static ConditionResult CreatesDomainErrorOnlyInErrorsClass(IType type)
    {
        // DomainError 自身（record の複製で、自分のコンストラクターを呼ぶ）は除く
        var createsError = type.FullName != typeof(DomainError).FullName
            && type.Dependencies
                .OfType<MethodCallDependency>()
                .Any(call => call.TargetMember.FullName.Contains(DomainErrorConstructor, StringComparison.Ordinal));
        var allowed = !createsError || type.Name.EndsWith("Errors", StringComparison.Ordinal);
        return new ConditionResult(type, allowed, "名前が Errors で終わらないクラスで、DomainError を作っている");
    }

    // Domain.Tests の DomainErrorCatalogTests と同じ形（例: "prediction.locked"、"source.quotaExceeded"）
    [GeneratedRegex(@"^[a-z]+(\.[a-z][a-zA-Z]*)+$")]
    private static partial Regex CodeFormat();
}
