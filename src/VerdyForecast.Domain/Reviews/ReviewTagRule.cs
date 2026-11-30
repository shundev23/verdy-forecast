using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Domain.Reviews;

/// <summary>
/// 試合後のレビューに付けられる戦術タグの決まり（作業指示書 3-2d）。
/// 画面 S3 の取得が出す選択肢と、レビューの保存の確かめで、同じ決まりを使う（画面で選べるのに保存で断られる、がないように）。
/// </summary>
public static class ReviewTagRule
{
    /// <summary>
    /// そのタグを、レビューに付けられるか。使用中のタグか、使用中でなくても、そのレビューにもう付いているタグ
    /// （使用中でなくしたタグが付いている過去のレビューを、そのまま保存し直せるように）。
    /// review が null なら、まだレビューがないので、使用中のタグだけ。
    /// </summary>
    public static bool CanAttach(Tag tag, MatchReview? review)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return tag.IsActive || (review is not null && review.Tags.Any(t => t.TagId == tag.Id));
    }
}
