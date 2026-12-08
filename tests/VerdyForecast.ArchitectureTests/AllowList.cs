using System.Text.RegularExpressions;
using ArchUnitNET.Fluent.Conditions;
using GenericParameter = ArchUnitNET.Domain.GenericParameter;
using IType = ArchUnitNET.Domain.IType;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// このアプリの型のうち、使ってよいもの（名前空間、ポートなどの型の完全名、その処理自身の型）。禁止するものを並べるのではなく、使ってよいものだけを並べる
/// （あとで足す型も、ここに書かない限り使えない）。画面の取得（<see cref="ScreenReadTests"/>）と、学習用のスナップショットの書き出し
/// （<see cref="SnapshotExportTests"/>）で使う。
/// </summary>
/// <param name="namespaces">使ってよい名前空間（その下の名前空間は含まない）。</param>
/// <param name="types">ほかに使ってよい型の完全名（ポートなど）。</param>
/// <param name="selfPattern">その処理自身の型の完全名のパターン（入れ子の型や、async のメソッドの中身の型も含める）。</param>
internal sealed class AllowList(string[] namespaces, string[] types, string selfPattern)
{
    public ConditionResult Check(IType type)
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

    private bool IsAllowed(IType target) =>
        namespaces.Contains(target.Namespace.FullName)
        || types.Contains(target.FullName)
        || Regex.IsMatch(target.FullName, selfPattern);
}
