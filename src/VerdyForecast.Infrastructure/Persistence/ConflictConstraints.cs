using VerdyForecast.Application.Common;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// 同時に保存したときにだけ違反する、一意の索引と主キーと外部キー（作業指示書の「4-1b の方針で決めたこと」「4-1b-2 で決めたこと」
/// 「4-1c で決めたこと」）。保存でこれらの違反（一意は 2601、2627、外部キーは 547）が起きたら、<see cref="EfUnitOfWork"/> が、決めたエラーの
/// <see cref="PersistenceConflictException"/>（409）にする。ここにない違反（取得元の ID の主キー、選手・タグ・試合への外部キー、CHECK、
/// 読み込みの誤りで起きた主キーの違反など）は変えない（プログラムの誤りを 409 に隠さない。取得元の ID は、取り込みのキューのやり直しに任せる）。
/// レーティングの記録と答え合わせの結果の主キー（TeamRatings、Evaluations）も変えない。計算し直す処理は同時に動かさない決まりなので
/// （4-1c の④）、違反はプログラムの誤りか、その決まりが崩れたしるしで、どちらも例外のアラートで気づくため（同じメッセージを2つの処理が
/// 同時に処理したとき（あとの保存が巻き戻る）や、コミットの途中で接続が切れて保存をやり直したとき（保存はできている）にも起きる）。
/// 名前がモデルの制約にあることは、結合テストの ConflictTests で確かめる。
/// </summary>
internal static class ConflictConstraints
{
    /// <summary>在籍中の選手の背番号（在籍中だけに絞った一意の索引）。</summary>
    public const string PlayersActiveShirtNumber = "IX_Players_ShirtNumber";

    /// <summary>戦術タグの種類と名前（文字をそのまま比べる一意の索引）。</summary>
    public const string TagsKindName = "IX_Tags_Kind_Name";

    /// <summary>自分の予想の主キー（1試合に1つ。同じ試合の予想を、2つの要求が同時に足したとき）。</summary>
    public const string MyPredictionsPrimaryKey = "PK_MyPredictions";

    /// <summary>試合後のレビューの主キー（1試合に1つ。同じ試合のレビューを、2つの要求が同時に足したとき）。</summary>
    public const string MatchReviewsPrimaryKey = "PK_MatchReviews";

    /// <summary>出場の記録の主キー（試合と選手。同じ選手の出場の記録を、2つの要求が同時に足したとき）。</summary>
    public const string PlayerAppearancesPrimaryKey = "PK_PlayerAppearances";

    /// <summary>採点の主キー（試合と選手。採点のなかった選手の採点を、2つの要求が同時に足したとき）。</summary>
    public const string PlayerRatingsPrimaryKey = "PK_PlayerRatings";

    /// <summary>MVP の主キー（試合と選手。同じ選手を、2つの要求が同時に MVP にしたとき）。</summary>
    public const string MatchMvpsPrimaryKey = "PK_MatchMvps";

    /// <summary>レビューのタグの主キー（試合とタグ。同じタグを、2つの要求が同時に付けたとき）。</summary>
    public const string ReviewTagsPrimaryKey = "PK_ReviewTags";

    /// <summary>スタッツの主キー（試合。スタッツのなかった試合に、2つの要求が同時にスタッツを入れたとき）。</summary>
    public const string MatchStatsPrimaryKey = "PK_MatchStats";

    /// <summary>MVP は1試合に1人（MatchReviews との1対1で付く一意の索引。2つの要求が同時に、別の選手を MVP にしたとき）。</summary>
    public const string MatchMvpsMatch = "IX_MatchMvps_MatchId";

    /// <summary>
    /// 処理済みのメッセージの主キー（同じメッセージを、2つの処理が同時に処理し、この主キーが最初にぶつかったとき。IProcessedMessageStore の約束で、
    /// あとの保存が処理の書き込みごと失敗し、キューから再び届いたときに処理済みとして扱われる）。
    /// </summary>
    public const string ProcessedMessagesPrimaryKey = "PK_ProcessedMessages";

    /// <summary>採点から出場の記録への外部キー（片方がその選手の出場の記録を消し、もう片方がその選手の採点を足したとき。順番はどちらでも）。</summary>
    public const string PlayerRatingsAppearance = "FK_PlayerRatings_PlayerAppearances_MatchId_PlayerId";

    /// <summary>MVP から出場の記録への外部キー（片方がその選手の出場の記録を消し、もう片方がその選手を MVP にしたとき。順番はどちらでも）。</summary>
    public const string MatchMvpsAppearance = "FK_MatchMvps_PlayerAppearances_MatchId_PlayerId";

    /// <summary>一意の索引と主キーの名前と、違反（2601、2627）したときのエラー。</summary>
    public static IReadOnlyDictionary<string, DomainError> UniqueErrors { get; } = new Dictionary<string, DomainError>(StringComparer.Ordinal)
    {
        [PlayersActiveShirtNumber] = PlayerErrors.ShirtNumberTaken,
        [TagsKindName] = TagErrors.NameTaken,
        [MyPredictionsPrimaryKey] = ApplicationErrors.ChangeConflict,
        [MatchReviewsPrimaryKey] = ApplicationErrors.ChangeConflict,
        [PlayerAppearancesPrimaryKey] = ApplicationErrors.ChangeConflict,
        [PlayerRatingsPrimaryKey] = ApplicationErrors.ChangeConflict,
        [MatchMvpsPrimaryKey] = ApplicationErrors.ChangeConflict,
        [ReviewTagsPrimaryKey] = ApplicationErrors.ChangeConflict,
        [MatchStatsPrimaryKey] = ApplicationErrors.ChangeConflict,
        [MatchMvpsMatch] = ApplicationErrors.ChangeConflict,
        [ProcessedMessagesPrimaryKey] = ApplicationErrors.ChangeConflict,
    };

    /// <summary>外部キーの名前と、違反（547）したときのエラー。</summary>
    public static IReadOnlyDictionary<string, DomainError> ForeignKeyErrors { get; } = new Dictionary<string, DomainError>(StringComparer.Ordinal)
    {
        [PlayerRatingsAppearance] = ApplicationErrors.ChangeConflict,
        [MatchMvpsAppearance] = ApplicationErrors.ChangeConflict,
    };
}
