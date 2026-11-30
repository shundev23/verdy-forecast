using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Reviews;

/// <summary>レビューに付けられるタグ（画面 S3 の選択肢と、レビューの保存で同じ決まり。作業指示書 3-2d）。</summary>
public class ReviewTagRuleTests
{
    private static readonly MatchId _matchId = new(10);

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void CanAttach_SavedReview_AllowsActiveTagOrTagAlreadyAttached(bool active, bool attached, bool expected)
    {
        // 使用中でなくしたタグも、もう付いているレビューなら付けたままにできる（過去のレビューを保存し直せるように）
        var tag = TagOf(1, active);
        var review = MatchReview.Start(_matchId);
        if (attached)
        {
            review.AddTag(tag.Id, TagSource.Manual);
        }

        ReviewTagRule.CanAttach(tag, review).ShouldBe(expected);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void CanAttach_NoReviewYet_AllowsOnlyActiveTag(bool active, bool expected) =>
        ReviewTagRule.CanAttach(TagOf(1, active), review: null).ShouldBe(expected);

    [Fact]
    public void CanAttach_InactiveTagWhileAnotherTagIsAttached_IsNotAllowed()
    {
        // 付いているかは、そのタグ自身で決める（ほかのタグが付いていても、使用中でないタグは付けられない）
        var review = MatchReview.Start(_matchId);
        review.AddTag(TagOf(2, active: true).Id, TagSource.Suggested);

        ReviewTagRule.CanAttach(TagOf(1, active: false), review).ShouldBeFalse();
    }

    private static Tag TagOf(int id, bool active)
    {
        var tag = Tag.Create(Make.NameOf("タグ" + id), TagKind.Good, TagKeywords.None).WithId(id);
        if (!active)
        {
            tag.Deactivate();
        }

        return tag;
    }
}
