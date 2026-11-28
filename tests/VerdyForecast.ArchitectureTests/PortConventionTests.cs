using System.Reflection;
using static VerdyForecast.ArchitectureTests.ProjectArchitecture;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// ポート（Application に置き、Infrastructure が実装するインターフェース。作業指示書 3-1）のきまり。
/// 実装は DB や外部のサービスを使うので、どのメソッドも非同期にして、取り消し（CancellationToken）を最後の引数で受け取る。
/// 名前が I で始まることは、ビルドのアナライザー（CA1715）でも確かめている。
/// </summary>
public class PortConventionTests
{
    private const string PortsNamespace = "VerdyForecast.Application.Ports";

    // Ports とその下の名前空間の型（フォルダーを分けても、きまりから外れないように）
    private static readonly Type[] _portsNamespaceTypes = ApplicationAssembly.GetTypes()
        .Where(type => type.Namespace is { } ns && (ns == PortsNamespace || ns.StartsWith(PortsNamespace + ".", StringComparison.Ordinal)))
        .ToArray();

    private static readonly Type[] _ports = _portsNamespaceTypes.Where(type => type.IsInterface).ToArray();

    [Fact]
    public void Ports_AreFound() =>
        // 名前空間を間違えると、下のテストが何も確かめずに通ってしまうので、見つかっていることを確かめる
        Assert.NotEmpty(_ports);

    [Fact]
    public void Ports_NamesStartWithI() =>
        Assert.Empty(_ports.Where(port => !port.Name.StartsWith('I')).Select(port => port.Name));

    [Fact]
    public void PortsNamespace_HasNoAbstractClasses() =>
        // ポートは interface にする。static クラス（PortErrors）は、IL では abstract かつ sealed なので除く
        Assert.Empty(_portsNamespaceTypes.Where(type => type.IsClass && type.IsAbstract && !type.IsSealed).Select(type => type.Name));

    [Fact]
    public void PortMethods_ReturnTask() =>
        Assert.Empty(PortMethods().Where(method => !typeof(Task).IsAssignableFrom(method.ReturnType)).Select(Describe));

    [Fact]
    public void PortMethods_TakeCancellationTokenLast() =>
        Assert.Empty(PortMethods().Where(method => !TakesCancellationTokenLast(method)).Select(Describe));

    // ポート自身と、継承したインターフェースのメンバーすべて（公開していないものや static のものも含む。プロパティやイベントは、
    // get_ や add_ のメソッドとして入るので、ここで見つかる）
    private static IEnumerable<MethodInfo> PortMethods() =>
        _ports.SelectMany(port => port.GetInterfaces().Prepend(port))
            .Distinct()
            .SelectMany(type => type.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly));

    private static bool TakesCancellationTokenLast(MethodInfo method)
    {
        var parameters = method.GetParameters();
        return parameters.Length > 0 && parameters[^1].ParameterType == typeof(CancellationToken);
    }

    private static string Describe(MethodInfo method) => method.DeclaringType!.Name + "." + method.Name;
}
