using System.Text.RegularExpressions;
using ArchUnitNET.Fluent.Conditions;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.xUnitV3;
using VerdyForecast.Application.Ports;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using static VerdyForecast.ArchitectureTests.ProjectArchitecture;
using GenericParameter = ArchUnitNET.Domain.GenericParameter;
using IType = ArchUnitNET.Domain.IType;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// 画面の取得は、読むだけで書き込まない。モデルの予想を見せるのは「モデルの予想を見る」操作だけで、そのときに見せた日時を記録する（脅威モデルの T11）。
/// 画面 S1（次の試合）と S2（自分の予想）の取得は、モデルの出力（予想、Elo、期待得点）を読まない（3-2b-2）。
/// 画面 S4（成績のまとめ）の取得は、終わった試合の答え合わせの結果を読むが、モデルの予想そのものは読まない（3-2b-3）。
/// 画面 S3（試合後のレビュー）と S6（マスタ管理）の取得も、モデルの出力を読まない。S3 は、タグの候補（AI にメモを送る）も使わない（3-2d）。
/// 禁止するものを並べるのではなく、使ってよいものだけを並べる（あとで足すユースケースやポートも、ここに書かない限り使えない。
/// 見る操作のユースケースを通して、間接にモデルの出力を返したり、保存したりすることもできない）。
/// どの取得も使ってよい Application.Common が使ってよいものも、ここで並べる（共通の部品を通して、間接に届かないように）。
/// </summary>
public class ScreenReadTests
{
    // S2 の取得は、見る操作と同じ名前空間にあるので、型の名前で選ぶ（async のメソッドの中身は、コンパイラーが作る入れ子の型に入る）
    private const string MyPredictionReadPattern =
        @"^VerdyForecast\.Application\.Predictions\.(GetMyPrediction|MyPredictionView|MyPredictionDetails)([+/].*)?$";

    // S4 の取得も、答え合わせの段階と同じ名前空間にあるので、型の名前で選ぶ
    private const string EvaluationSummaryReadPattern = @"^VerdyForecast\.Application\.Evaluation\.GetEvaluationSummary([+/].*)?$";

    // S3 の取得も、レビューの保存と同じ名前空間にあるので、型の名前で選ぶ（名前空間ごと許すと、保存のユースケースを呼べてしまう）
    private const string MatchReviewReadPattern =
        @"^VerdyForecast\.Application\.Reviews\.(GetMatchReview|MatchReviewView|MatchReviewDetails|ReviewAppearance|ReviewMvp|ReviewTagDetails|SelectablePlayer|SelectableTag)([+/].*)?$";

    // S6 の取得も、3-2e で登録と変更を同じ名前空間に足すので、型の名前で選ぶ
    private const string MastersReadPattern = @"^VerdyForecast\.Application\.Masters\.(GetMasters|MastersView|MasterPlayer|MasterTag)([+/].*)?$";

    private const string CommonPattern = @"^VerdyForecast\.Application\.Common\.";

    // S1 と S2 で使ってよい、このアプリの名前空間（モデルの出力の Forecasting、Ratings、Evaluation と、ほかのユースケースは入れない）と、
    // 読むだけのポート（IUnitOfWork や、モデルの予想、バージョン、レーティング、答え合わせのポートは入れない）
    private static readonly AllowList _nextMatchAndMyPrediction = new(
        [
            "VerdyForecast.Domain.Common",
            "VerdyForecast.Domain.Matches",
            "VerdyForecast.Domain.Teams",
            "VerdyForecast.Domain.Predictions",
            "VerdyForecast.Application.Common",
            "VerdyForecast.Application.Home",
        ],
        [typeof(IMatchRepository).FullName!, typeof(ITeamRepository).FullName!, typeof(IMyPredictionRepository).FullName!],
        MyPredictionReadPattern);

    // S4 で使ってよいもの（答え合わせの結果とまとめ方は Domain.Evaluation。モデルの予想、自分の予想、IUnitOfWork のポートは入れない）
    private static readonly AllowList _evaluationSummary = new(
        [
            "VerdyForecast.Domain.Common",
            "VerdyForecast.Domain.Matches",
            "VerdyForecast.Domain.Teams",
            "VerdyForecast.Domain.Evaluation",
            "VerdyForecast.Application.Common",
        ],
        [typeof(IMatchRepository).FullName!, typeof(ITeamRepository).FullName!, typeof(IEvaluationRepository).FullName!],
        EvaluationSummaryReadPattern);

    // S3 で使ってよいもの（レビュー、選手、タグは Domain の値だけ。タグの候補の Application.Tags と ITagSuggester、監査ログ、IUnitOfWork は入れない）
    private static readonly AllowList _matchReview = new(
        [
            "VerdyForecast.Domain.Common",
            "VerdyForecast.Domain.Matches",
            "VerdyForecast.Domain.Teams",
            "VerdyForecast.Domain.Reviews",
            "VerdyForecast.Domain.Players",
            "VerdyForecast.Domain.Tags",
            "VerdyForecast.Application.Common",
        ],
        [
            typeof(IMatchRepository).FullName!,
            typeof(ITeamRepository).FullName!,
            typeof(IMatchReviewRepository).FullName!,
            typeof(IPlayerRepository).FullName!,
            typeof(ITagRepository).FullName!,
        ],
        MatchReviewReadPattern);

    // S6 で使ってよいもの（選手名簿とタグのマスタだけ。Application.Common は、どの取得も使ってよい）
    private static readonly AllowList _masters = new(
        ["VerdyForecast.Domain.Common", "VerdyForecast.Domain.Players", "VerdyForecast.Domain.Tags", "VerdyForecast.Application.Common"],
        [typeof(IPlayerRepository).FullName!, typeof(ITagRepository).FullName!],
        MastersReadPattern);

    // Application.Common で使ってよいもの（Domain の Common、Matches、Teams と、ヴェルディのチームを探すための ITeamRepository と、
    // 設定の値の ExternalId だけ）
    private static readonly AllowList _common = new(
        ["VerdyForecast.Domain.Common", "VerdyForecast.Domain.Matches", "VerdyForecast.Domain.Teams"],
        [typeof(ITeamRepository).FullName!, typeof(ExternalId).FullName!],
        CommonPattern);

    [Fact]
    public void NextMatchAndMyPredictionReads_DependOnlyOnAllowedTypes() =>
        NextMatchAndMyPredictionReads()
            .Should()
            .FollowCustomCondition(_nextMatchAndMyPrediction.Check, "このアプリの型は、使ってよいものだけに依存する")
            .Because("モデルの予想は「モデルの予想を見る」操作でだけ見せて、そのときに見せた日時を記録する（画面の取得では見せず、書き込みもしない。T11）")
            .Check(Architecture);

    [Fact]
    public void EvaluationSummaryRead_DependsOnlyOnAllowedTypes() =>
        EvaluationSummaryRead()
            .Should()
            .FollowCustomCondition(_evaluationSummary.Check, "このアプリの型は、使ってよいものだけに依存する")
            .Because("成績のまとめは、終わった試合の答え合わせの結果だけを読み、モデルの予想を見せず、書き込みもしない（T11）")
            .Check(Architecture);

    [Fact]
    public void MatchReviewRead_DependsOnlyOnAllowedTypes() =>
        MatchReviewRead()
            .Should()
            .FollowCustomCondition(_matchReview.Check, "このアプリの型は、使ってよいものだけに依存する")
            .Because("試合後のレビューの取得は、モデルの予想を見せず、メモを AI に送らず、書き込みもしない（T11、R4）")
            .Check(Architecture);

    [Fact]
    public void MastersRead_DependsOnlyOnAllowedTypes() =>
        MastersRead()
            .Should()
            .FollowCustomCondition(_masters.Check, "このアプリの型は、使ってよいものだけに依存する")
            .Because("マスタの取得は、選手名簿とタグのマスタだけを読み、書き込みもしない")
            .Check(Architecture);

    [Fact]
    public void CommonTypes_DependOnlyOnAllowedTypes() =>
        CommonTypes()
            .Should()
            .FollowCustomCondition(_common.Check, "このアプリの型は、使ってよいものだけに依存する")
            .Because("どの画面の取得も Application.Common を使ってよいので、共通の部品を通して、モデルの出力を読んだり、書き込んだり、外部を呼んだりできないようにする（T11）")
            .Check(Architecture);

    [Fact]
    public void ScreenReadRules_CoverAllReads()
    {
        // 名前を変えたときに、上のルールが黙って何も確かめなくならないように
        var covered = NextMatchAndMyPredictionReads().GetObjects(Architecture)
            .Concat(EvaluationSummaryRead().GetObjects(Architecture))
            .Concat(MatchReviewRead().GetObjects(Architecture))
            .Concat(MastersRead().GetObjects(Architecture))
            .Select(type => type.Name)
            .ToList();

        Assert.Contains("GetNextMatch", covered);
        Assert.Contains("NextMatchView", covered);
        Assert.Contains("GetMyPrediction", covered);
        Assert.Contains("MyPredictionView", covered);
        Assert.Contains("MyPredictionDetails", covered);
        Assert.Contains("GetEvaluationSummary", covered);
        Assert.Contains("GetMatchReview", covered);
        Assert.Contains("MatchReviewView", covered);
        Assert.Contains("MatchReviewDetails", covered);
        Assert.Contains("ReviewAppearance", covered);
        Assert.Contains("ReviewMvp", covered);
        Assert.Contains("ReviewTagDetails", covered);
        Assert.Contains("SelectablePlayer", covered);
        Assert.Contains("SelectableTag", covered);
        Assert.Contains("GetMasters", covered);
        Assert.Contains("MastersView", covered);
        Assert.Contains("MasterPlayer", covered);
        Assert.Contains("MasterTag", covered);
    }

    [Fact]
    public void CommonRule_CoversCommonTypes()
    {
        // 名前空間を変えたときに、Application.Common のルールが黙って何も確かめなくならないように
        var covered = CommonTypes().GetObjects(Architecture).Select(type => type.Name).ToList();

        Assert.Contains("VerdyTeamSettings", covered);
        Assert.Contains("VerdySchedule", covered);
        Assert.Contains("ApplicationErrors", covered);
    }

    private static GivenTypesConjunction NextMatchAndMyPredictionReads() =>
        Types().That().ResideInNamespaceOrBelow("VerdyForecast.Application.Home")
            .Or().HaveFullNameMatching(MyPredictionReadPattern);

    private static GivenTypesConjunction EvaluationSummaryRead() =>
        Types().That().HaveFullNameMatching(EvaluationSummaryReadPattern);

    private static GivenTypesConjunction MatchReviewRead() =>
        Types().That().HaveFullNameMatching(MatchReviewReadPattern);

    private static GivenTypesConjunction MastersRead() =>
        Types().That().HaveFullNameMatching(MastersReadPattern);

    private static GivenTypesConjunction CommonTypes() =>
        Types().That().ResideInNamespaceOrBelow("VerdyForecast.Application.Common");

    // 使ってよいもの（名前空間、ポート、その取得自身の型）
    private sealed class AllowList(string[] namespaces, string[] ports, string selfPattern)
    {
        public ConditionResult Check(IType type)
        {
            var notAllowed = type.Dependencies
                .Select(dependency => dependency.Target)
                .Where(target => target is not GenericParameter && IsOurs(target) && !IsAllowed(target))
                .Select(target => target.FullName)
                .Distinct()
                .Order(StringComparer.Ordinal)
                .ToList();

            return new ConditionResult(type, notAllowed.Count == 0, "使ってよいもの以外に依存している: " + string.Join(", ", notAllowed));
        }

        // .NET の標準ライブラリや、コンパイラーが作る型は対象にしない（外部ライブラリは ExternalDependencyTests で確かめている）
        private static bool IsOurs(IType target)
        {
            var ns = target.Namespace.FullName;
            return ns == "VerdyForecast" || ns.StartsWith("VerdyForecast.", StringComparison.Ordinal);
        }

        private bool IsAllowed(IType target) =>
            namespaces.Contains(target.Namespace.FullName)
            || ports.Contains(target.FullName)
            || Regex.IsMatch(target.FullName, selfPattern);
    }
}
