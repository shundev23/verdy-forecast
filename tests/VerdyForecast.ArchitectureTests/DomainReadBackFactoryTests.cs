using System.Reflection;
using ArchUnitNET.Domain.Dependencies;
using ArchUnitNET.Fluent.Conditions;
using ArchUnitNET.xUnitV3;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Ratings;
using static VerdyForecast.ArchitectureTests.ProjectArchitecture;
using IType = ArchUnitNET.Domain.IType;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// DB から読み戻すために Domain に足した公開のメソッド（作業指示書の「4-1c で決めたこと」）。予想を作るのは MatchForecaster だけという
/// Domain の作り方を通らずにインスタンスを作る道なので、呼ぶのは Infrastructure（DB からの読み戻し）だけにする。
/// RatingTable.Restore は、テストだけが使う internal のメソッド（①）なので、src のどこからも呼ばない。
/// 呼び出しは、呼び出し先の完全な名前で見つける（SystemClockTests と同じ）。名前は typeof と nameof で作るので、型やメソッドの名前を変えると
/// コンパイルで気づける。名前空間を移したときなどに、何も見つけずに通ってしまわないように、Infrastructure が呼んでいることも確かめる。
/// </summary>
public class DomainReadBackFactoryTests
{
    // internal なので nameof が使えない。この名前のメソッドがあることは RatingTableRestore_IsInternal で確かめる
    private const string RatingTableRestoreName = "Restore";

    // 呼び出し先の完全な名前（戻り値の型 名前空間.型::メソッド(引数)）に含まれる「型の完全な名前::メソッド名(」。引数の違う版もすべて当たる
    private static readonly string[] _readBackFactories =
    [
        Pattern(typeof(Forecast), nameof(Forecast.Restore)),
        Pattern(typeof(ScoreDistribution), nameof(ScoreDistribution.Restore)),
    ];

    private static readonly string[] _ratingTableRestore = [Pattern(typeof(RatingTable), RatingTableRestoreName)];

    [Fact]
    public void ReadBackFactories_AreNotCalledOutsideInfrastructure() =>
        TypesIn(DomainAssembly, ApplicationAssembly, ApiAssembly, FunctionsAssembly).Should()
            .FollowCustomCondition(type => DoesNotCall(type, _readBackFactories), "読み戻しのメソッドを呼ばない（呼ぶのは Infrastructure だけ）")
            .WithoutRequiringPositiveResults()
            .Check(Architecture);

    [Fact]
    public void RatingTableRestore_IsNotCalledFromSource() =>
        TypesIn(DomainAssembly, ApplicationAssembly, InfrastructureAssembly, ApiAssembly, FunctionsAssembly).Should()
            .FollowCustomCondition(type => DoesNotCall(type, _ratingTableRestore), "RatingTable.Restore を呼ばない（テストだけが使う）")
            .WithoutRequiringPositiveResults()
            .Check(Architecture);

    [Fact]
    public void Infrastructure_CallsEveryReadBackFactory()
    {
        // 上のルールの名前が、本当に呼び出しに当たることを確かめる（当たらない名前だと、上のルールは何も確かめずに通る）
        var called = TypesIn(InfrastructureAssembly).GetObjects(Architecture)
            .SelectMany(type => type.Dependencies.OfType<MethodCallDependency>())
            .Select(call => call.TargetMember.FullName)
            .ToList();

        foreach (var factory in _readBackFactories)
        {
            Assert.Contains(called, member => member.Contains(factory, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void RatingTableRestore_IsInternal()
    {
        var restore = typeof(RatingTable).GetMethod(RatingTableRestoreName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        Assert.NotNull(restore);
        Assert.True(restore.IsAssembly, "RatingTable.Restore が internal ではない");
    }

    [Fact]
    public void PublicRestoreMethods_AreOnlyTheReadBackFactories()
    {
        // 読み戻しのメソッドを足したら、上の一覧にも足す（呼ぶ場所を確かめるため。一覧そのものと比べるので、足し忘れても、
        // 一覧から消しても落ちる）
        var factories = DomainAssembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.Name == "Restore")
            .Select(method => Pattern(method.DeclaringType!, method.Name))
            .Distinct()
            .Order(StringComparer.Ordinal);

        Assert.Equal(_readBackFactories.Order(StringComparer.Ordinal), factories);
    }

    private static string Pattern(Type type, string method) => type.FullName + "::" + method + "(";

    private static ConditionResult DoesNotCall(IType type, string[] patterns)
    {
        var calls = type.Dependencies
            .OfType<MethodCallDependency>()
            .Select(call => call.TargetMember.FullName)
            .Where(member => patterns.Any(pattern => member.Contains(pattern, StringComparison.Ordinal)))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        return new ConditionResult(type, calls.Count == 0, "呼んでいる: " + string.Join(", ", calls));
    }
}
