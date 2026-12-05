namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>
/// CHECK の式を作る（作業指示書の「4-1 の方針で決めたこと」。DB の CHECK は、EF Core の読み方で値が変わるものにだけ付ける）。
/// </summary>
internal static class CheckConstraints
{
    /// <summary>
    /// 列挙の列が、定義された名前だけ（例: [Status] IN (N'Scheduled', N'Postponed', N'Finished')）。EF Core の標準の変換は、空の文字列や
    /// 数字の文字列も列挙の値として読んでしまうため。列の照合順序を BIN2 にするので、大文字と小文字の違う名前も入らない。
    /// 列挙に値を足したら、モデルの差分として新しいマイグレーションに出る。NULL 可の列の NULL は、CHECK が断らない（式が UNKNOWN になる）。
    /// </summary>
    public static string DefinedNames<TEnum>(string column)
        where TEnum : struct, Enum =>
        $"[{column}] IN (" + string.Join(", ", Enum.GetNames<TEnum>().Select(name => "N'" + name + "'")) + ")";

    /// <summary>
    /// 列がすべてそろうか、すべて NULL か（任意の複合型の列）。EF Core 10 は、任意の複合型が null かを1つの列だけで決め、
    /// ほかの列の NULL を 0 などで埋めて読むので、片方だけの行を DB に入れない。
    /// </summary>
    public static string AllOrNone(params string[] columns) => $"({AllNull(columns)}) OR ({NoneNull(columns)})";

    /// <summary>列がすべて NULL。</summary>
    public static string AllNull(params string[] columns) => string.Join(" AND ", columns.Select(column => $"[{column}] IS NULL"));

    /// <summary>列がどれも NULL でない。</summary>
    public static string NoneNull(params string[] columns) => string.Join(" AND ", columns.Select(column => $"[{column}] IS NOT NULL"));
}
