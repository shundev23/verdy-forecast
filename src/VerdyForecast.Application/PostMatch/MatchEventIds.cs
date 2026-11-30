using System.Security.Cryptography;
using System.Text;
using VerdyForecast.Application.Ports;

namespace VerdyForecast.Application.PostMatch;

/// <summary>
/// 試合後の処理の、次のメッセージの ID（作業指示書 3-2c）。受け取ったメッセージの ID と次の段階から決まる値にして、何度送り直しても同じ ID にする
/// （受け取った側が、処理済みの記録で二重処理を防げるように）。
/// SHA-256 から作る名前ベースの ID（RFC 9562 の版8）。MD5 と SHA-1 は、ビルドの規則（CA5350、CA5351）で使えない。
/// 作り方を変えると、キューに残ったメッセージの次の ID が変わり、二重処理を防げなくなるので、値をテストで固定している（ProcessMatchEventTests）。
/// </summary>
internal static class MatchEventIds
{
    // この用途だけの名前空間（ほかの名前ベースの ID と重ならないように）。変えない
    private static readonly Guid _namespace = new("8f3c5d1a-2b7e-4c96-a0d4-5e1b9c7f2a63");

    /// <summary>
    /// 受け取ったメッセージの次のメッセージの ID。名前空間の16バイト、受け取った ID の16バイト（どちらも RFC 9562 のバイト順）、
    /// 次の段階の固定の名前（UTF-8）をつなげた SHA-256 の、先頭の16バイトに、版8と RFC の variant のビットを入れる。
    /// 段階の名前は、列挙の名前を変えても ID が変わらないように、ここで固定の文字列にしている。
    /// </summary>
    public static Guid NextId(Guid receivedId, MatchEventType nextType)
    {
        var name = nextType switch
        {
            MatchEventType.ResultImported => "ResultImported",
            MatchEventType.RatingsRecalculated => "RatingsRecalculated",
            _ => throw new ArgumentOutOfRangeException(nameof(nextType), nextType, "次の段階になる種類ではありません。"),
        };

        byte[] input = [.. _namespace.ToByteArray(bigEndian: true), .. receivedId.ToByteArray(bigEndian: true), .. Encoding.UTF8.GetBytes(name)];
        var bytes = SHA256.HashData(input).AsSpan(0, 16).ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
