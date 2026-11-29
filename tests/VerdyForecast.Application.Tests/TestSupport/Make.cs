using VerdyForecast.Application.Reviews;
using VerdyForecast.Application.Tests.Fakes;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Tests.TestSupport;

/// <summary>テスト用の、正しい値の作り方。値はすべて作り物。</summary>
internal static class Make
{
    public static Name NameOf(string value = "テスト") => Name.Create(value).ShouldSucceed();

    public static TeamScore TeamScoreOf(int goalsFor, int goalsAgainst) => TeamScore.Create(goalsFor, goalsAgainst).ShouldSucceed();

    public static OutcomePercentages PercentagesOf(int win, int draw, int loss) => OutcomePercentages.Create(win, draw, loss).ShouldSucceed();

    public static RatingScore RatingOf(decimal value) => RatingScore.Create(value).ShouldSucceed();

    /// <summary>ID 付きの選手（名簿の1人）。背番号を指定しなければ、ID と同じ番号にする。</summary>
    public static Player PlayerOf(int id, Position position = Position.Midfielder, int? shirtNumber = null) =>
        Player.Register(NameOf("選手" + id), ShirtNumber.Create(shirtNumber ?? id).ShouldSucceed(), position).WithId(id);

    /// <summary>ID 付きの戦術タグ。</summary>
    public static Tag TagOf(int id, string name, TagKind kind, params string[] keywords) =>
        Tag.Create(NameOf(name), kind, TagKeywords.Create(keywords).ShouldSucceed()).WithId(id);

    public static AppearanceInput AppearanceOf(
        int playerId,
        int minutes = 90,
        int goals = 0,
        int assists = 0,
        int yellowCards = 0,
        bool sentOff = false,
        int ownGoals = 0) =>
        new(new PlayerId(playerId), minutes, goals, assists, yellowCards, sentOff, ownGoals);

    public static FinalRatingInput FinalOf(int playerId, decimal score) => new(new PlayerId(playerId), score);

    /// <summary>
    /// モデルのバージョン（値は作り物）。Elo の設定と係数を指定しなければ、既定の Elo と、ホーム 0.3・アウェイ 0.1・傾き 0.12 の係数。
    /// 「参考値」の判定は、指定しなければ、ベースラインに勝てた（参考値ではない）。
    /// </summary>
    public static ModelVersion ModelVersionOf(
        string name,
        DateTimeOffset coefficientsDataCutoff,
        EloSettings? elo = null,
        GoalModelCoefficients? coefficients = null,
        bool beatsBaselines = true) =>
        ModelVersion.Create(
            NameOf(name),
            elo ?? EloSettings.Default,
            coefficients ?? GoalModelCoefficients.Create(0.3, 0.1, 0.12).ShouldSucceed(),
            KickoffTime.From(coefficientsDataCutoff),
            beatsBaselines);

    public static TeamStatsInput TeamStatsOf(
        int? possessionPercent = null,
        int? shots = null,
        int? shotsOnTarget = null,
        int? cornerKicks = null,
        decimal? distanceKm = null,
        int? sprints = null) =>
        new(possessionPercent, shots, shotsOnTarget, cornerKicks, distanceKm, sprints);
}
