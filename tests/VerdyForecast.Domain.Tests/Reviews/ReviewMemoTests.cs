using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Reviews;

/// <summary>試合後のレビューのメモ（作業指示書 D10。2,000文字まで）。</summary>
public class ReviewMemoTests
{
    [Fact]
    public void Create_Text_KeepsItAsWritten()
    {
        // 前後の空白や改行も、書いたとおりに残す。HTML のような文字も、そのまま文字として残す
        var text = "  前半の守備が良かった。\n<b>太字</b>\n";

        ReviewMemo.Create(text).ShouldSucceed().Value.ShouldBe(text);
    }

    [Fact]
    public void Create_Null_IsEmpty() => ReviewMemo.Create(null).ShouldSucceed().Value.ShouldBe(string.Empty);

    [Fact]
    public void Create_MaxLength_Succeeds() => ReviewMemo.Create(new string('あ', 2000)).ShouldSucceed();

    [Fact]
    public void Create_OverMaxLength_FailsWithMemoTooLong() =>
        ReviewMemo.Create(new string('あ', 2001)).ShouldFailWith(ReviewErrors.MemoTooLong);

    [Fact]
    public void Create_CountsUtf16Units()
    {
        // BMP の外の文字（絵文字など）は、2文字と数える（画面の文字数と、DB の nvarchar と同じ数え方）
        var emojis = string.Concat(Enumerable.Repeat(char.ConvertFromUtf32(0x1F600), 1000));

        ReviewMemo.Create(emojis).ShouldSucceed();
        ReviewMemo.Create(emojis + "あ").ShouldFailWith(ReviewErrors.MemoTooLong);
    }

    [Fact]
    public void Create_AnyCharacters_AreKept()
    {
        // メモは文字の種類を確かめない（貼り付けた文章が断られないように。作業指示書 3-3）
        var text = "タブ\tゼロ幅" + (char)0x200B + "NUL" + (char)0x0000;

        ReviewMemo.Create(text).ShouldSucceed().Value.ShouldBe(text);
    }

    [Fact]
    public void ToString_DoesNotReturnText() =>
        ReviewMemo.Create("私的なメモ").ShouldSucceed().ToString().ShouldNotBeNull().ShouldNotContain("私的なメモ");
}
