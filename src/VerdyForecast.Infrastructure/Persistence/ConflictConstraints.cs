using VerdyForecast.Application.Common;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// 同時に保存したときにだけ違反する、一意の索引と主キー（作業指示書の「4-1b の方針で決めたこと」）。保存でこれらの違反（2601、2627）が起きたら、
/// <see cref="EfUnitOfWork"/> が、決めたエラーの <see cref="PersistenceConflictException"/>（409）にする。ここにない違反（取得元の ID の主キー、
/// 読み込みの誤りで起きた主キーの違反など）は変えない（プログラムの誤りを 409 に隠さない。取得元の ID は、取り込みのキューのやり直しに任せる）。
/// 名前がモデルの索引と主キーにあることは、結合テストの ConflictTests で確かめる。
/// </summary>
internal static class ConflictConstraints
{
    /// <summary>在籍中の選手の背番号（在籍中だけに絞った一意の索引）。</summary>
    public const string PlayersActiveShirtNumber = "IX_Players_ShirtNumber";

    /// <summary>戦術タグの種類と名前（文字をそのまま比べる一意の索引）。</summary>
    public const string TagsKindName = "IX_Tags_Kind_Name";

    /// <summary>自分の予想の主キー（1試合に1つ。同じ試合の予想を、2つの要求が同時に足したとき）。</summary>
    public const string MyPredictionsPrimaryKey = "PK_MyPredictions";

    /// <summary>制約の名前と、違反したときのエラー。</summary>
    public static IReadOnlyDictionary<string, DomainError> Errors { get; } = new Dictionary<string, DomainError>(StringComparer.Ordinal)
    {
        [PlayersActiveShirtNumber] = PlayerErrors.ShirtNumberTaken,
        [TagsKindName] = TagErrors.NameTaken,
        [MyPredictionsPrimaryKey] = ApplicationErrors.ChangeConflict,
    };
}
