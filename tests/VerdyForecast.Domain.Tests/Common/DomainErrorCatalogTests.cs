using System.Reflection;
using System.Text.RegularExpressions;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Domain.Tests.Common;

/// <summary>
/// Domain のすべてのエラー（*Errors クラスの値）の確認。
/// 画面と API は Code で処理を分けるので、Code が重なったり、形が崩れたりしていないかを確かめる。
/// </summary>
public partial class DomainErrorCatalogTests
{
    private static readonly DomainError[] _allErrors = typeof(DomainError).Assembly.GetTypes()
        .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
        .Where(field => field.FieldType == typeof(DomainError))
        .Select(field => (DomainError)field.GetValue(null)!)
        .ToArray();

    [Fact]
    public void AllErrors_IncludesEveryErrorClass()
    {
        // リフレクションで見つけられていないと、下のテストが何も確かめずに通ってしまうので、各クラスから1つずつ確かめる
        _allErrors.ShouldContain(CommonErrors.NameRequired);
        _allErrors.ShouldContain(MatchErrors.InvalidSeason);
        _allErrors.ShouldContain(ImportErrors.DifferentMatch);
        _allErrors.ShouldContain(PlayerErrors.ShirtNumberOutOfRange);
        _allErrors.ShouldContain(PredictionErrors.Locked);
        _allErrors.ShouldContain(ReviewErrors.PlayerNotInRoster);
        _allErrors.ShouldContain(RatingErrors.OutOfOrder);
        _allErrors.ShouldContain(ForecastErrors.NotConverged);
        _allErrors.ShouldContain(EvaluationErrors.NoEvaluations);
        _allErrors.ShouldContain(TagErrors.KeywordRequired);
    }

    [Fact]
    public void Codes_AreUnique() => _allErrors.Select(e => e.Code).ShouldBeUnique();

    [Fact]
    public void Codes_AreLowerCamelCaseWordsSeparatedByDots() =>
        _allErrors.Select(e => e.Code).Where(code => !CodeFormat().IsMatch(code)).ShouldBeEmpty();

    [Fact]
    public void Messages_AreSentencesEndingWithPeriod() =>
        _allErrors.Where(e => e.Message.Length < 2 || !e.Message.EndsWith('。')).Select(e => e.Code).ShouldBeEmpty();

    // 例: "prediction.locked"、"appearance.secondYellowWithoutSendingOff"
    [GeneratedRegex(@"^[a-z]+(\.[a-z][a-zA-Z]*)+$")]
    private static partial Regex CodeFormat();
}
