using System.Globalization;
using System.Text;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Infrastructure.Storage;

/// <summary>学習用のスナップショットの、1つの表の CSV。</summary>
/// <param name="Table">表の名前（ファイルの名前の、拡張子を除いた部分）。</param>
/// <param name="Content">中身（UTF-8。BOM なし）。</param>
/// <param name="Rows">見出しを除いた行の数。</param>
internal sealed record SnapshotCsvFile(string Table, byte[] Content, int Rows);

/// <summary>
/// 学習用のスナップショットを、表ごとの CSV にする（作業指示書 4-2b。analysis/ の Python で読む）。
/// <list type="bullet">
/// <item>RFC 4180 の形（区切りは ,、行の終わりは CRLF、1行目は見出し）。文字は UTF-8 で、BOM を付けない。行がなくても見出しは書く。</item>
/// <item>見出しと、列挙の値は、小文字の英数字と _ だけ（列挙の名前を変えても、CSV の値が変わらないように、値を1つずつ書く）。</item>
/// <item>数は、環境の言語に関係なく同じ形（インバリアント カルチャ）。小数（double）は、元の値に戻せるいちばん短い形。採点と走行距離（decimal）は、
/// 入れた桁のまま。真偽は true と false。日時は UTC の yyyy-MM-ddTHH:mm:ss.fffffffZ。値がないときは空。</item>
/// <item>名前などの文字の値は、, と " と改行を含むときに " で囲む（中の " は2つ重ねる）。表計算ソフトで開いたときに数式として動かないように、
/// = + - @ タブ 改行で始まるときは、先頭に ' を付ける（CSV インジェクションの対策。security.md の A05）。全角の ＝ ＋ － ＠ で始まるときも付ける
/// （全角の記号を数式の始まりとして扱う表計算ソフトや設定があっても困らないように。念のための守りで、表計算ソフトでの動きは確かめていない）。</item>
/// </list>
/// 定義されていない列挙の値は、プログラムの誤りとして例外にする（何も書く前に、全部の表を作る）。
/// </summary>
internal static class SnapshotCsv
{
    /// <summary>表の名前（ファイルの順）。</summary>
    public static readonly IReadOnlyList<string> Tables =
    [
        "matches",
        "model_forecasts",
        "model_score_probabilities",
        "my_predictions",
        "evaluations",
        "player_reviews",
        "review_tags",
        "match_stats",
    ];

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>表ごとの CSV を、<see cref="Tables"/> の順に作る。</summary>
    public static IReadOnlyList<SnapshotCsvFile> Write(Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return
        [
            Table(
                Tables[0],
                ["match_id", "season", "kickoff_utc", "home_team_id", "home_team", "away_team_id", "away_team", "home_goals", "away_goals", "was_suspended", "verdy_side"],
                snapshot.Matches,
                m =>
                [
                    Int(m.MatchId.Value), Text(m.Season.Value), Utc(m.Kickoff), Int(m.HomeTeamId.Value), Text(m.HomeTeamName.Value),
                    Int(m.AwayTeamId.Value), Text(m.AwayTeamName.Value), Int(m.Score.Home), Int(m.Score.Away), Bool(m.WasSuspended), SideOf(m.VerdySide),
                ]),
            Table(
                Tables[1],
                [
                    "match_id", "model_version", "created_at_utc", "data_as_of_utc", "elo_start_season", "burn_in", "home_rating_before", "away_rating_before",
                    "home_expected_goals", "away_expected_goals", "home_win", "draw", "away_win", "most_likely_home_goals", "most_likely_away_goals",
                ],
                snapshot.Forecasts,
                f =>
                [
                    Int(f.Forecast.MatchId.Value), Text(f.Forecast.ModelVersionName.Value), Utc(f.Forecast.CreatedAt), Utc(f.Forecast.DataAsOf),
                    Text(f.Forecast.EloStartSeason.Value), Bool(f.IsBurnIn), Double(f.Forecast.HomeRatingBefore), Double(f.Forecast.AwayRatingBefore),
                    Double(f.Forecast.ExpectedGoals.Home), Double(f.Forecast.ExpectedGoals.Away), Double(f.Forecast.Outcomes.HomeWin),
                    Double(f.Forecast.Outcomes.Draw), Double(f.Forecast.Outcomes.AwayWin), Int(f.Forecast.MostLikelyScore.Home), Int(f.Forecast.MostLikelyScore.Away),
                ]),
            Table(
                Tables[2],
                ["match_id", "home_goals", "away_goals", "probability"],
                snapshot.Forecasts.SelectMany(f => f.Forecast.Distribution.All.Select(p => (f.Forecast.MatchId, p.Score, p.Probability))),
                p => [Int(p.MatchId.Value), Int(p.Score.Home), Int(p.Score.Away), Double(p.Probability)]),
            Table(
                Tables[3],
                [
                    "match_id", "version", "choice", "verdy_goals", "opponent_goals", "entered_win", "entered_draw", "entered_loss",
                    "evaluation_win", "evaluation_draw", "evaluation_loss", "evaluation_source", "updated_at_utc", "entered_at_utc", "model_revealed_at_utc",
                ],
                snapshot.MyPredictions,
                p =>
                [
                    Int(p.MatchId.Value), VersionOf(p.Version), OutcomeOf(p.Choice), Int(p.PredictedScore.GoalsFor), Int(p.PredictedScore.GoalsAgainst),
                    Int(p.Percentages?.Win), Int(p.Percentages?.Draw), Int(p.Percentages?.Loss),
                    Int(p.EvaluationPercentages.Win), Int(p.EvaluationPercentages.Draw), Int(p.EvaluationPercentages.Loss), SourceOf(p.EvaluationSource),
                    Utc(p.UpdatedAt), Utc(p.EnteredAt), Utc(p.ModelRevealedAt),
                ]),
            Table(
                Tables[4],
                [
                    "match_id", "subject", "rps", "brier", "log_loss", "hit", "exact_score", "goal_difference", "model_version", "forecast_created_at_utc",
                    "forecast_data_as_of_utc",
                ],
                snapshot.Evaluations,
                e =>
                [
                    Int(e.MatchId.Value), SubjectOf(e.Subject), Double(e.Evaluation.Outcome.Rps), Double(e.Evaluation.Outcome.Brier),
                    Double(e.Evaluation.Outcome.LogLoss), Bool(e.Evaluation.Outcome.Hit), Bool(e.Evaluation.Score?.ExactScore), Bool(e.Evaluation.Score?.GoalDifference),
                    Text(e.Forecast?.ModelVersionName.Value), Utc(e.Forecast?.CreatedAt), Utc(e.Forecast?.DataAsOf),
                ]),
            Table(
                Tables[5],
                [
                    "match_id", "player_id", "player_name", "position", "minutes", "goals", "assists", "yellow_cards", "sent_off", "own_goals",
                    "reference_rating", "final_rating", "mvp",
                ],
                snapshot.PlayerReviews,
                p =>
                [
                    Int(p.MatchId.Value), Int(p.PlayerId.Value), Text(p.PlayerName.Value), PositionOf(p.Position), Int(p.Appearance.Minutes), Int(p.Appearance.Goals),
                    Int(p.Appearance.Assists), Int(p.Appearance.YellowCards), Bool(p.Appearance.SentOff), Int(p.Appearance.OwnGoals),
                    Decimal(p.Rating?.Reference?.Value), Decimal(p.Rating?.Final?.Value), MvpOf(p.Mvp),
                ]),
            Table(
                Tables[6],
                ["match_id", "tag_id", "tag_name", "tag_kind", "source"],
                snapshot.ReviewTags,
                t => [Int(t.MatchId.Value), Int(t.TagId.Value), Text(t.TagName.Value), KindOf(t.Kind), TagSourceOf(t.Source)]),
            Table(
                Tables[7],
                ["match_id", "team", "possession_percent", "shots", "shots_on_target", "corner_kicks", "distance_km", "sprints"],
                snapshot.TeamStats,
                s =>
                [
                    Int(s.MatchId.Value), s.IsVerdy ? "verdy" : "opponent", Int(s.Stats.PossessionPercent), Int(s.Stats.Shots), Int(s.Stats.ShotsOnTarget),
                    Int(s.Stats.CornerKicks), Decimal(s.Stats.DistanceKm), Int(s.Stats.Sprints),
                ]),
        ];
    }

    private static SnapshotCsvFile Table<T>(string name, string[] headers, IEnumerable<T> rows, Func<T, string[]> cells)
    {
        var text = new StringBuilder();
        AppendLine(text, headers);
        var count = 0;
        foreach (var row in rows)
        {
            AppendLine(text, cells(row));
            count++;
        }

        return new SnapshotCsvFile(name, _utf8.GetBytes(text.ToString()), count);
    }

    private static void AppendLine(StringBuilder text, string[] cells) => text.AppendJoin(',', cells).Append("\r\n");

    private static string Int(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static string Double(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Decimal(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static string Bool(bool? value) => value switch
    {
        null => string.Empty,
        true => "true",
        false => "false",
    };

    private static string Utc(DateTimeOffset? value) =>
        value?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>
    /// 文字の値の欄（数式として動かないように ' を付けてから、必要なら " で囲む）。いまの値は、どれも前後の空白を除いた名前なので、タブと改行で
    /// 始まることはないが、名前でない文字の値を足しても守れるように、確かめておく。全角の ＝ ＋ － ＠ も、念のために同じく扱う。
    /// </summary>
    internal static string Text(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n' or '\uFF1D' or '\uFF0B' or '\uFF0D' or '\uFF20')
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static string SideOf(Side? side) => side switch
    {
        null => string.Empty,
        Side.Home => "home",
        Side.Away => "away",
        _ => throw Undefined(side),
    };

    private static string VersionOf(MyPredictionVersion version) => version switch
    {
        MyPredictionVersion.BeforeModelReveal => "before_model_reveal",
        MyPredictionVersion.Final => "final",
        _ => throw Undefined(version),
    };

    private static string OutcomeOf(TeamOutcome outcome) => outcome switch
    {
        TeamOutcome.Win => "win",
        TeamOutcome.Draw => "draw",
        TeamOutcome.Loss => "loss",
        _ => throw Undefined(outcome),
    };

    private static string SourceOf(EvaluationPercentagesSource source) => source switch
    {
        EvaluationPercentagesSource.Entered => "entered",
        EvaluationPercentagesSource.ConvertedByRuleV1 => "converted_by_rule_v1",
        _ => throw Undefined(source),
    };

    private static string SubjectOf(EvaluationSubject subject) => subject switch
    {
        EvaluationSubject.Model => "model",
        EvaluationSubject.MyPredictionBeforeReveal => "my_prediction_before_reveal",
        EvaluationSubject.MyPredictionFinal => "my_prediction_final",
        EvaluationSubject.UniformBaseline => "uniform_baseline",
        EvaluationSubject.LeagueFrequencyBaseline => "league_frequency_baseline",
        _ => throw Undefined(subject),
    };

    private static string PositionOf(Position position) => position switch
    {
        Position.Goalkeeper => "goalkeeper",
        Position.Defender => "defender",
        Position.Midfielder => "midfielder",
        Position.Forward => "forward",
        _ => throw Undefined(position),
    };

    private static string MvpOf(MvpSelection? mvp) => mvp switch
    {
        null => string.Empty,
        { IsManual: true } => "manual",
        _ => "auto",
    };

    private static string KindOf(TagKind kind) => kind switch
    {
        TagKind.Good => "good",
        TagKind.Bad => "bad",
        _ => throw Undefined(kind),
    };

    private static string TagSourceOf(TagSource source) => source switch
    {
        TagSource.Suggested => "suggested",
        TagSource.Manual => "manual",
        _ => throw Undefined(source),
    };

    private static InvalidOperationException Undefined<T>(T value) =>
        new($"スナップショットに、定義されていない {typeof(T).Name} の値があります: {value}");
}
