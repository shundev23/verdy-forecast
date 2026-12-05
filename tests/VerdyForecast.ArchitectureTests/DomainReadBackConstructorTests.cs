using System.Reflection;
using System.Runtime.CompilerServices;
using VerdyForecast.Domain.Predictions;
using static VerdyForecast.ArchitectureTests.ProjectArchitecture;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// DB から読み戻すために Domain に足した、引数なしのコンストラクター（作業指示書の「4-1 の方針で決めたこと」）。
/// Domain の決まり（予想のロックと値の確かめ、写しを作るのは RecordModelRevealed だけ。脅威モデルの T10、T11）を通らずに
/// インスタンスを作る道なので、EF Core（リフレクション）からだけ使えるように private にし、足すときはここの一覧にも足す。
/// </summary>
public class DomainReadBackConstructorTests
{
    // 4-1b-2 で MatchStats を足す
    private static readonly Type[] _readBackTypes = [typeof(MyPrediction), typeof(PredictionSnapshot)];

    [Fact]
    public void ReadBackConstructors_ArePrivate()
    {
        foreach (var type in _readBackTypes)
        {
            var constructor = ParameterlessConstructorOf(type);

            Assert.NotNull(constructor);
            Assert.True(constructor.IsPrivate, type.Name + " の引数なしのコンストラクターが private ではない");
        }
    }

    [Fact]
    public void NonPublicParameterlessConstructors_AreOnlyTheReadBackOnes()
    {
        // 引数なしで作れる道（public でないもの）が、知らないうちに増えていないこと。コンパイラーが作る型は除く
        var types = DomainAssembly.GetTypes()
            .Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .Where(type => ParameterlessConstructorOf(type) is { IsPublic: false })
            .Select(type => type.FullName)
            .Order(StringComparer.Ordinal);

        Assert.Equal(_readBackTypes.Select(type => type.FullName).Order(StringComparer.Ordinal), types);
    }

    private static ConstructorInfo? ParameterlessConstructorOf(Type type) =>
        type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes);
}
