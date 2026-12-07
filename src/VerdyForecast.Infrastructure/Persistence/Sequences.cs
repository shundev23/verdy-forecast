using Microsoft.EntityFrameworkCore;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// ID の採番（作業指示書 3-1 のポートの約束「足したときに ID が決まる」）。表ごとのシーケンスから、EF Core の HiLo で10個ずつ取って、
/// リポジトリの AddAsync のときに ID を入れる（保存の前でも、ほかの行から参照できる）。番号は飛ぶことがあり、足した順に並ぶとは限らない。
/// 取った範囲は、プロセスの中に接続先の DB ごとに残る（同じ名前の DB を作り直すと番号が重なるので、テストの DB は毎回新しい名前にする）。
/// </summary>
internal static class Sequences
{
    public const string TeamIds = "TeamIds";

    public const string MatchIds = "MatchIds";

    public const string PlayerIds = "PlayerIds";

    public const string TagIds = "TagIds";

    /// <summary>モデルの予想の ID（Domain にはない。作った日時が同じ予想の、並びの順を決める）。</summary>
    public const string ForecastIds = "ForecastIds";

    /// <summary>
    /// D9 の最初のリストの行数。マイグレーションで、決めた ID（1〜16）を表の順に入れるので、タグの採番はその次から始める
    /// （作業指示書の「4-1b の方針で決めたこと」。結合テストの InitialTagsTests で、行と、あとから足したタグの ID を確かめる）。
    /// </summary>
    public const int InitialTagCount = 16;

    /// <summary>1回の往復で取る ID の数。</summary>
    public const int BlockSize = 10;

    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.HasSequence<int>(TeamIds).IncrementsBy(BlockSize);
        modelBuilder.HasSequence<int>(MatchIds).IncrementsBy(BlockSize);
        modelBuilder.HasSequence<int>(PlayerIds).IncrementsBy(BlockSize);
        modelBuilder.HasSequence<int>(TagIds).StartsAt(InitialTagCount + 1).IncrementsBy(BlockSize);
        modelBuilder.HasSequence<int>(ForecastIds).IncrementsBy(BlockSize);
    }
}
