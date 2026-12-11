using System.Globalization;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Matches;

public class SeasonTests
{
    [Theory]
    [InlineData("2025")]
    [InlineData("1993")]
    [InlineData("2099")]
    [InlineData("2026-27")]
    [InlineData("1999-00")]
    [InlineData("2099-00")]
    public void Create_ValidFormat_Succeeds(string value) =>
        Season.Create(value).ShouldSucceed().Value.ShouldBe(value);

    [Fact]
    public void Create_WithSurroundingSpaces_TrimsValue() =>
        Season.Create(" 2026-27 ").ShouldSucceed().Value.ShouldBe("2026-27");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("25")]
    [InlineData("1992")]
    [InlineData("2100")]
    [InlineData("2026-28")]
    [InlineData("2026-26")]
    [InlineData("2026-2")]
    [InlineData("2026/27")]
    [InlineData("2026-2a")]

    // 数字でない文字を読み飛ばすと「2」になり、次の年（2002）の下2桁と合ってしまう形
    [InlineData("2001-2x")]
    [InlineData("2026-27-28")]
    [InlineData("20a6")]
    [InlineData("２０２５")]
    [InlineData("-2025")]
    public void Create_InvalidFormat_Fails(string? value) =>
        Season.Create(value).ShouldFailWith(MatchErrors.InvalidSeason);

    [Fact]
    public void ToString_ReturnsValue() => Make.SeasonOf("2026-27").ToString().ShouldBe("2026-27");

    // シーズンの期間は、日本時間の0時で区切り、始まりを含み、終わりを含まない（作業指示書の「4-3 の方針で決めたこと」）
    [Theory]
    [InlineData("2025", "2025-01-01T00:00:00+09:00", true)]
    [InlineData("2025", "2024-12-31T23:59:59.9999999+09:00", false)]
    [InlineData("2025", "2025-12-31T23:59:59.9999999+09:00", true)]
    [InlineData("2025", "2026-01-01T00:00:00+09:00", false)]
    [InlineData("1993", "1993-05-15T19:30:00+09:00", true)]
    [InlineData("2026", "2026-01-01T00:00:00+09:00", true)]
    [InlineData("2026", "2025-12-31T23:59:59.9999999+09:00", false)]
    [InlineData("2026", "2026-06-30T23:59:59.9999999+09:00", true)]
    [InlineData("2026", "2026-07-01T00:00:00+09:00", false)]
    [InlineData("2026-27", "2026-07-01T00:00:00+09:00", true)]
    [InlineData("2026-27", "2026-06-30T23:59:59.9999999+09:00", false)]
    [InlineData("2026-27", "2027-06-30T23:59:59.9999999+09:00", true)]
    [InlineData("2026-27", "2027-07-01T00:00:00+09:00", false)]
    [InlineData("2099-00", "2099-07-01T00:00:00+09:00", true)]
    [InlineData("2099-00", "2099-06-30T23:59:59.9999999+09:00", false)]
    [InlineData("2099-00", "2100-06-30T23:59:59.9999999+09:00", true)]
    [InlineData("2099-00", "2100-07-01T00:00:00+09:00", false)]

    // UTC で届いても、日本時間で見る（日本時間の7月1日0時は、UTC の6月30日15時）
    [InlineData("2026-27", "2026-06-30T15:00:00Z", true)]
    [InlineData("2026-27", "2026-06-30T14:59:59.9999999Z", false)]
    public void Contains_FollowsPeriodInJapanTime(string season, string kickoff, bool expected) =>
        Make.SeasonOf(season).Contains(KickoffOf(kickoff)).ShouldBe(expected);

    // 続くシーズンの期間には、すき間も重なりもない（境目の時刻は、どれか1つのシーズンだけに入る）
    [Theory]
    [InlineData("2025-12-31T23:59:59.9999999+09:00", "2025")]
    [InlineData("2026-01-01T00:00:00+09:00", "2026")]
    [InlineData("2026-06-30T23:59:59.9999999+09:00", "2026")]
    [InlineData("2026-07-01T00:00:00+09:00", "2026-27")]
    [InlineData("2027-06-30T23:59:59.9999999+09:00", "2026-27")]
    [InlineData("2027-07-01T00:00:00+09:00", "2027-28")]
    public void Contains_AdjacentSeasons_OnlyOneContainsBoundary(string kickoff, string expected)
    {
        string[] seasons = ["2024", "2025", "2026", "2026-27", "2027-28"];
        var time = KickoffOf(kickoff);

        seasons.Where(season => Make.SeasonOf(season).Contains(time)).ShouldBe([expected]);
    }

    // J1 にない形のシーズン（2027年からの年だけの形と、2025年までの「2024-25」の形）には期間がなく、どのキックオフも入らない
    [Theory]
    [InlineData("2027", "2027-03-01T00:00:00+09:00")]
    [InlineData("2099", "2099-03-01T00:00:00+09:00")]
    [InlineData("2025-26", "2025-09-01T00:00:00+09:00")]
    [InlineData("2025-26", "2026-03-01T00:00:00+09:00")]
    [InlineData("1999-00", "1999-09-01T00:00:00+09:00")]
    public void Contains_FormWithoutPeriod_IsFalse(string season, string kickoff) =>
        Make.SeasonOf(season).Contains(KickoffOf(kickoff)).ShouldBeFalse();

    private static KickoffTime KickoffOf(string value) =>
        KickoffTime.From(DateTimeOffset.Parse(value, CultureInfo.InvariantCulture));
}
