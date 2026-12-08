using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.xUnitV3;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Snapshots;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Reviews;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using static VerdyForecast.ArchitectureTests.ProjectArchitecture;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// 学習用のスナップショットの書き出し（作業指示書 4-2b）は、読むだけで、DB に書き込まない（保存はスナップショットのポートだけ）。
/// 入れるのは終わった試合のものだけ（脅威モデルの T11）で、選び方は ExportSnapshot のテストで確かめる。ここでは、書き出しが、
/// モデルの予想を見たことの記録（見る操作）や、ほかのユースケース、IUnitOfWork、監査ログ、タグの候補（AI にメモを送る）、メッセージの送信を
/// 使えないこと、書き出す型がメモの本文を持たないこと、スナップショットを保存するのは書き出しだけであることを確かめる。
/// </summary>
public class SnapshotExportTests
{
    private const string SnapshotsPattern = @"^VerdyForecast\.Application\.Snapshots\.";

    // 使ってよいもの（Domain の値と計算、読むだけのポート、スナップショットのポートとその型）
    private static readonly AllowList _export = new(
        [
            "VerdyForecast.Domain.Common",
            "VerdyForecast.Domain.Matches",
            "VerdyForecast.Domain.Teams",
            "VerdyForecast.Domain.Forecasting",
            "VerdyForecast.Domain.Predictions",
            "VerdyForecast.Domain.Evaluation",
            "VerdyForecast.Domain.Reviews",
            "VerdyForecast.Domain.Players",
            "VerdyForecast.Domain.Tags",
            "VerdyForecast.Application.Common",
        ],
        [
            typeof(IMatchRepository).FullName!,
            typeof(ITeamRepository).FullName!,
            typeof(IForecastRepository).FullName!,
            typeof(IMyPredictionRepository).FullName!,
            typeof(IEvaluationRepository).FullName!,
            typeof(IMatchReviewRepository).FullName!,
            typeof(IPlayerRepository).FullName!,
            typeof(ITagRepository).FullName!,
            typeof(ISnapshotStore).FullName!,
            typeof(Snapshot).FullName!,
            typeof(SnapshotMatch).FullName!,
            typeof(SnapshotForecast).FullName!,
            typeof(SnapshotMyPrediction).FullName!,
            typeof(SnapshotPlayerReview).FullName!,
            typeof(SnapshotReviewTag).FullName!,
            typeof(SnapshotTeamStats).FullName!,
            typeof(SnapshotRecord).FullName!,
            typeof(SnapshotFile).FullName!,
        ],
        SnapshotsPattern);

    [Fact]
    public void SnapshotExport_DependsOnlyOnAllowedTypes() =>
        SnapshotExport()
            .Should()
            .FollowCustomCondition(_export.Check, "このアプリの型は、使ってよいものだけに依存する")
            .Because("書き出しは読むだけで、DB に書き込まない。モデルの予想を見たことを記録せず、メモを AI に送らず、メッセージも送らない（T11、R4）")
            .Check(Architecture);

    [Fact]
    public void SnapshotStore_IsUsedOnlyBySnapshotExportInApplication() =>
        TypesIn(ApplicationAssembly).And().DoNotHaveFullNameMatching(@"^VerdyForecast\.Application\.(Snapshots|Ports)\.")
            .Should()
            .NotDependOnAny(typeof(ISnapshotStore))
            .Because("スナップショットに入れるのは終わった試合のものだけ（T11）。選ぶのは書き出しのユースケースだけにする")
            .Check(Architecture);

    [Fact]
    public void SnapshotTypes_CarryNoMemo()
    {
        // メモの本文は書き出さない（自分が決定）。書き出す型から、プロパティを入れ子の型や一覧の中身までたどって確かめる
        var types = ReachableAppTypes.Of(typeof(Snapshot));

        Assert.Contains(typeof(SnapshotPlayerReview), types);
        Assert.Contains(typeof(PlayerRating), types);
        Assert.Contains(typeof(TeamMatchStats), types);
        Assert.DoesNotContain(typeof(MatchReview), types);
        Assert.DoesNotContain(typeof(ReviewMemo), types);
        Assert.DoesNotContain(typeof(MyPrediction), types);
        Assert.Empty(types.SelectMany(type => type.GetProperties()).Where(p => p.Name.Contains("Memo", StringComparison.Ordinal)).Select(p => p.DeclaringType!.Name + "." + p.Name));
    }

    [Fact]
    public void SnapshotExportRule_CoversTheUseCase()
    {
        // 名前空間を変えたときに、上のルールが黙って何も確かめなくならないように
        var covered = SnapshotExport().GetObjects(Architecture).Select(type => type.Name).ToList();

        Assert.Contains(nameof(ExportSnapshot), covered);
        var parameters = typeof(ExportSnapshot).GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToList();
        Assert.Contains(typeof(ISnapshotStore), parameters);
    }

    private static GivenTypesConjunction SnapshotExport() =>
        Types().That().HaveFullNameMatching(SnapshotsPattern);
}
