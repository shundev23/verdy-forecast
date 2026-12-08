namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// 型の公開のプロパティを、入れ子の型や一覧の中身までたどって届く、このアプリの型。ログに出す処理の結果や、書き出すデータに、
/// 入れてはいけない型が入っていないかを確かめるために使う。
/// </summary>
internal static class ReachableAppTypes
{
    /// <summary>
    /// このアプリの型（VerdyForecast で始まる名前空間）のうち、<paramref name="root"/> から公開のプロパティの型をたどって届く型
    /// （<paramref name="root"/> 自身を含む。Nullable、ジェネリックの型引数、配列の中身も見る）。
    /// </summary>
    public static HashSet<Type> Of(Type root)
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
