using ArchUnitNET.xUnitV3;
using VerdyForecast.Application.Forecasts;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.PostMatch;
using static VerdyForecast.ArchitectureTests.ProjectArchitecture;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// 試合後の処理のメッセージを送ることと、処理済みの記録を使うことは、Application の中では PostMatch（試合後の処理）だけにする（作業指示書 3-2c-2）。
/// ほかのユースケースからメッセージを送ると、処理済みの記録と一緒に保存してから送る決まりから外れるため（脅威モデルの T21）。
/// 7-2 で作る、終わった試合のメッセージを送る処理も PostMatch に置く。ポートを実装する Infrastructure と、DI の登録をする Api と Functions は対象外。
/// </summary>
public class PostMatchPortTests
{
    // PostMatch とポート自身（入れ子の型や、async のメソッドの中身の型も含む）
    private const string AllowedPattern = @"^VerdyForecast\.Application\.(PostMatch|Ports)\.";

    [Fact]
    public void MessagePorts_AreUsedOnlyByPostMatchInApplication() =>
        TypesIn(ApplicationAssembly).And().DoNotHaveFullNameMatching(AllowedPattern)
            .Should()
            .NotDependOnAny(typeof(IEventPublisher), typeof(IProcessedMessageStore))
            .Because("試合後の処理のメッセージは、処理済みの記録と一緒に保存してから送る（T21）。送るのは PostMatch だけにする")
            .Check(Architecture);

    [Fact]
    public void MatchEventProcessing_CarriesNoForecastContents()
    {
        // 処理の結果は 7-3 がログに出す。モデルの予想の中身（確率、期待得点、Elo、スコアの分布）は、ログから見えないように入れない
        // （脅威モデルの T11。予想を見せるのは「モデルの予想を見る」操作だけ）。プロパティの型を、入れ子の型や一覧の中身までたどって確かめる
        var types = ReachableAppTypes(typeof(MatchEventProcessing));

        Assert.Contains(typeof(ForecastStageSummary), types);
        Assert.DoesNotContain(typeof(ForecastUpdate), types);
        Assert.Empty(types.Where(type => type.Namespace is "VerdyForecast.Domain.Forecasting" or "VerdyForecast.Domain.Ratings").Select(type => type.FullName));
    }

    [Fact]
    public void PostMatch_UsesMessagePorts()
    {
        // 名前空間を変えたときに、上のルールが、使ってよい型まで禁止してしまっていないかを確かめる
        var parameters = typeof(ProcessMatchEvent).GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToList();

        Assert.Contains(typeof(IEventPublisher), parameters);
        Assert.Contains(typeof(IProcessedMessageStore), parameters);
        Assert.Matches(AllowedPattern, typeof(ProcessMatchEvent).FullName!);
    }

    // このアプリの型（VerdyForecast で始まる名前空間）のうち、公開のプロパティの型をたどって届く型（Nullable、ジェネリックの型引数、配列の中身も見る）
    private static HashSet<Type> ReachableAppTypes(Type root)
    {
        var found = new HashSet<Type>();
        var pending = new Stack<Type>([root]);
        while (pending.TryPop(out var type))
        {
            if (type.IsGenericType || type.IsArray)
            {
                foreach (var inner in type.IsArray ? [type.GetElementType()!] : type.GetGenericArguments())
                {
                    pending.Push(inner);
                }

                continue;
            }

            if (type.Namespace?.StartsWith("VerdyForecast.", StringComparison.Ordinal) != true || !found.Add(type))
            {
                continue;
            }

            foreach (var property in type.GetProperties())
            {
                pending.Push(property.PropertyType);
            }
        }

        return found;
    }
}
