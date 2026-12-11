using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Matches;

/// <summary>
/// 取得元の試合1つを、DB の試合に反映する決まり（作業指示書 3-2c）。
/// 試合は 2026-27 シーズンのチーム1 対 チーム2（キックオフは 2026年11月28日 05:00 UTC）。取り込む時刻は、守り（脅威モデルの T33）のテストのほかは、どのキックオフよりも後。
/// </summary>
public class MatchImportTests
{
    private static readonly Season _season = Make.SeasonOf("2026-27");
    private static readonly TeamId _home = new(1);
    private static readonly TeamId _away = new(2);
    private static readonly KickoffTime _kickoff = Make.KickoffAt(28, 5);
    private static readonly KickoffTime _moved = Make.KickoffAt(30, 10);
    private static readonly DateTimeOffset _now = new(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);

    /// <summary>DB の試合の状態。</summary>
    public enum Stored
    {
        /// <summary>予定</summary>
        Scheduled,

        /// <summary>延期</summary>
        Postponed,

        /// <summary>中断（延期の状態で、中断の印がある）</summary>
        Suspended,

        /// <summary>中断のあと、同じ日時に決め直した（予定の状態で、中断の印がある）</summary>
        SuspendedRescheduled,
    }

    /// <summary>取得元のキックオフ。</summary>
    public enum SourceKickoff
    {
        /// <summary>DB と同じ</summary>
        Same,

        /// <summary>DB と違う（2日後）</summary>
        Moved,

        /// <summary>決まっていない（null）</summary>
        None,
    }

    // 終わっていない試合の表。期待するのは、状態、キックオフが変わったか、中断の印、変えたか（終わったときのスコアは 2-1）。
    // 取り込む時刻はキックオフより後なので、予定の試合が延期・中断・終わったと届いて後ろに動く行は、T33 の守りで止めない側も確かめている。
    // 予定の試合が予定か試合中のまま、後ろに動くか、決まっていない（null）になる行は、守りで止まるので、この下の守りのテストで確かめる
    [Theory]
    [InlineData(Stored.Scheduled, SourceMatchStatus.Scheduled, SourceKickoff.Same, MatchStatus.Scheduled, false, false, false)]
    [InlineData(Stored.Scheduled, SourceMatchStatus.InProgress, SourceKickoff.Same, MatchStatus.Scheduled, false, false, false)]
    [InlineData(Stored.Scheduled, SourceMatchStatus.Postponed, SourceKickoff.Same, MatchStatus.Postponed, false, false, true)]
    [InlineData(Stored.Scheduled, SourceMatchStatus.Postponed, SourceKickoff.Moved, MatchStatus.Postponed, true, false, true)]
    [InlineData(Stored.Scheduled, SourceMatchStatus.Postponed, SourceKickoff.None, MatchStatus.Postponed, false, false, true)]
    [InlineData(Stored.Scheduled, SourceMatchStatus.Suspended, SourceKickoff.Same, MatchStatus.Postponed, false, true, true)]
    [InlineData(Stored.Scheduled, SourceMatchStatus.Suspended, SourceKickoff.Moved, MatchStatus.Postponed, true, true, true)]
    [InlineData(Stored.Scheduled, SourceMatchStatus.Suspended, SourceKickoff.None, MatchStatus.Postponed, false, true, true)]
    [InlineData(Stored.Scheduled, SourceMatchStatus.Finished, SourceKickoff.Same, MatchStatus.Finished, false, false, true)]
    [InlineData(Stored.Scheduled, SourceMatchStatus.Finished, SourceKickoff.Moved, MatchStatus.Finished, true, false, true)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Scheduled, SourceKickoff.Same, MatchStatus.Scheduled, false, false, true)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Scheduled, SourceKickoff.Moved, MatchStatus.Scheduled, true, false, true)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Scheduled, SourceKickoff.None, MatchStatus.Postponed, false, false, false)]
    [InlineData(Stored.Postponed, SourceMatchStatus.InProgress, SourceKickoff.Same, MatchStatus.Scheduled, false, false, true)]
    [InlineData(Stored.Postponed, SourceMatchStatus.InProgress, SourceKickoff.Moved, MatchStatus.Scheduled, true, false, true)]
    [InlineData(Stored.Postponed, SourceMatchStatus.InProgress, SourceKickoff.None, MatchStatus.Postponed, false, false, false)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Postponed, SourceKickoff.Same, MatchStatus.Postponed, false, false, false)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Postponed, SourceKickoff.Moved, MatchStatus.Postponed, true, false, true)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Postponed, SourceKickoff.None, MatchStatus.Postponed, false, false, false)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Suspended, SourceKickoff.Same, MatchStatus.Postponed, false, true, true)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Suspended, SourceKickoff.Moved, MatchStatus.Postponed, true, true, true)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Suspended, SourceKickoff.None, MatchStatus.Postponed, false, true, true)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Finished, SourceKickoff.Same, MatchStatus.Finished, false, false, true)]
    [InlineData(Stored.Postponed, SourceMatchStatus.Finished, SourceKickoff.Moved, MatchStatus.Finished, true, false, true)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Scheduled, SourceKickoff.Same, MatchStatus.Scheduled, false, true, true)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Scheduled, SourceKickoff.Moved, MatchStatus.Scheduled, true, true, true)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Scheduled, SourceKickoff.None, MatchStatus.Postponed, false, true, false)]
    [InlineData(Stored.Suspended, SourceMatchStatus.InProgress, SourceKickoff.Same, MatchStatus.Scheduled, false, true, true)]
    [InlineData(Stored.Suspended, SourceMatchStatus.InProgress, SourceKickoff.Moved, MatchStatus.Scheduled, true, true, true)]
    [InlineData(Stored.Suspended, SourceMatchStatus.InProgress, SourceKickoff.None, MatchStatus.Postponed, false, true, false)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Postponed, SourceKickoff.Same, MatchStatus.Postponed, false, true, false)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Postponed, SourceKickoff.Moved, MatchStatus.Postponed, true, true, true)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Postponed, SourceKickoff.None, MatchStatus.Postponed, false, true, false)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Suspended, SourceKickoff.Same, MatchStatus.Postponed, false, true, false)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Suspended, SourceKickoff.Moved, MatchStatus.Postponed, true, true, true)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Suspended, SourceKickoff.None, MatchStatus.Postponed, false, true, false)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Finished, SourceKickoff.Same, MatchStatus.Finished, false, true, true)]
    [InlineData(Stored.Suspended, SourceMatchStatus.Finished, SourceKickoff.Moved, MatchStatus.Finished, true, true, true)]
    [InlineData(Stored.SuspendedRescheduled, SourceMatchStatus.Scheduled, SourceKickoff.Same, MatchStatus.Scheduled, false, true, false)]
    [InlineData(Stored.SuspendedRescheduled, SourceMatchStatus.Postponed, SourceKickoff.Same, MatchStatus.Postponed, false, true, true)]
    [InlineData(Stored.SuspendedRescheduled, SourceMatchStatus.Suspended, SourceKickoff.Same, MatchStatus.Postponed, false, true, true)]
    [InlineData(Stored.SuspendedRescheduled, SourceMatchStatus.Finished, SourceKickoff.Same, MatchStatus.Finished, false, true, true)]
    public void Apply_UnfinishedMatch_FollowsTable(
        Stored stored,
        SourceMatchStatus status,
        SourceKickoff kickoff,
        MatchStatus expectedStatus,
        bool expectedKickoffMoved,
        bool expectedSuspended,
        bool expectedChanged)
    {
        var match = StoredMatch(stored);
        var source = State(status, kickoff switch
        {
            SourceKickoff.Same => _kickoff,
            SourceKickoff.Moved => _moved,
            _ => null,
        });

        var result = MatchImport.Apply(match, _season, _home, _away, source, _now);

        result.ShouldBe(new MatchImportResult(expectedChanged, Discrepancy: null));
        match.Status.ShouldBe(expectedStatus);
        match.Kickoff.ShouldBe(expectedKickoffMoved ? _moved : _kickoff);
        match.WasSuspended.ShouldBe(expectedSuspended);
        match.Score.ShouldBe(expectedStatus == MatchStatus.Finished ? Make.ScoreOf(2, 1) : null);
    }

    // 脅威モデルの T33 の守り。予定の試合が、予定か試合中のまま、後ろに動くか、決まっていない（null）になるとき、キックオフを過ぎていたら止める
    // （キックオフちょうどは過ぎたとみなす。予想のロックと同じ境目）。過ぎる前なら、後ろに動かすか、延期にする
    [Theory]
    [InlineData(SourceMatchStatus.Scheduled, SourceKickoff.Moved, -1, true)]
    [InlineData(SourceMatchStatus.Scheduled, SourceKickoff.Moved, 0, false)]
    [InlineData(SourceMatchStatus.Scheduled, SourceKickoff.Moved, 1, false)]
    [InlineData(SourceMatchStatus.InProgress, SourceKickoff.Moved, -1, true)]
    [InlineData(SourceMatchStatus.InProgress, SourceKickoff.Moved, 0, false)]
    [InlineData(SourceMatchStatus.InProgress, SourceKickoff.Moved, 1, false)]
    [InlineData(SourceMatchStatus.Scheduled, SourceKickoff.None, -1, true)]
    [InlineData(SourceMatchStatus.Scheduled, SourceKickoff.None, 0, false)]
    [InlineData(SourceMatchStatus.Scheduled, SourceKickoff.None, 1, false)]
    [InlineData(SourceMatchStatus.InProgress, SourceKickoff.None, -1, true)]
    [InlineData(SourceMatchStatus.InProgress, SourceKickoff.None, 0, false)]
    [InlineData(SourceMatchStatus.InProgress, SourceKickoff.None, 1, false)]
    public void Apply_ScheduledDelayed_ChangesOnlyBeforeKickoff(SourceMatchStatus status, SourceKickoff kickoff, int ticksFromKickoff, bool expectedChanged)
    {
        var match = StoredMatch(Stored.Scheduled);
        var now = _kickoff.Utc.AddTicks(ticksFromKickoff);
        var moved = kickoff == SourceKickoff.Moved;

        var result = MatchImport.Apply(match, _season, _home, _away, State(status, moved ? _moved : null), now);

        result.ShouldBe(expectedChanged
            ? new MatchImportResult(Changed: true, Discrepancy: null)
            : new MatchImportResult(Changed: false, ImportErrors.KickoffMovedLaterAfterKickoff));
        match.Status.ShouldBe(expectedChanged && !moved ? MatchStatus.Postponed : MatchStatus.Scheduled);
        match.Kickoff.ShouldBe(expectedChanged && moved ? _moved : _kickoff);

        // 止めたときは、予想を入れ直せる状態に戻らない
        match.IsOpenForPredictionsAt(now).ShouldBe(expectedChanged && moved);
    }

    [Fact]
    public void Apply_UndecidedThenLaterAfterKickoff_StaysLocked()
    {
        // キックオフを過ぎてから、予定のまま日時が決まっていない（null）と届き、次の取り込みで後ろの日時で届いても、
        // 予想を入れ直せる状態に戻らない（取得元が延期と言わないまま、延期を通って決め直されないように）
        var match = StoredMatch(Stored.Scheduled);
        var now = _kickoff.Utc.AddHours(1);

        MatchImport.Apply(match, _season, _home, _away, State(SourceMatchStatus.Scheduled, null), now)
            .ShouldBe(new MatchImportResult(Changed: false, ImportErrors.KickoffMovedLaterAfterKickoff));
        MatchImport.Apply(match, _season, _home, _away, State(SourceMatchStatus.Scheduled, _moved), now)
            .ShouldBe(new MatchImportResult(Changed: false, ImportErrors.KickoffMovedLaterAfterKickoff));

        (match.Status, match.Kickoff).ShouldBe((MatchStatus.Scheduled, _kickoff));
        match.IsOpenForPredictionsAt(now).ShouldBeFalse();
    }

    [Fact]
    public void Apply_SuspendedRescheduledMovedLaterAfterKickoff_ReportsDiscrepancy()
    {
        // 中断のあとに決め直した試合も、予定のまま後ろに動いたら止める（中断の印は残す）
        var match = StoredMatch(Stored.SuspendedRescheduled);

        MatchImport.Apply(match, _season, _home, _away, State(SourceMatchStatus.Scheduled, _moved), _now)
            .ShouldBe(new MatchImportResult(Changed: false, ImportErrors.KickoffMovedLaterAfterKickoff));

        match.Status.ShouldBe(MatchStatus.Scheduled);
        match.Kickoff.ShouldBe(_kickoff);
        match.WasSuspended.ShouldBeTrue();
    }

    [Theory]
    [InlineData(SourceMatchStatus.Scheduled)]
    [InlineData(SourceMatchStatus.InProgress)]
    public void Apply_ScheduledMovedEarlierAfterKickoff_MovesKickoff(SourceMatchStatus status)
    {
        // 早まったときは止めない（キックオフを過ぎたままなので、どちらにしてもロックしたまま）
        var match = StoredMatch(Stored.Scheduled);
        var earlier = KickoffTime.From(_kickoff.Utc.AddHours(-2));

        MatchImport.Apply(match, _season, _home, _away, State(status, earlier), _now)
            .ShouldBe(new MatchImportResult(Changed: true, Discrepancy: null));

        match.Kickoff.ShouldBe(earlier);
        match.IsOpenForPredictionsAt(_now).ShouldBeFalse();
    }

    [Fact]
    public void Apply_FinishedWithEarlierKickoff_MovesKickoffBeforeRecordingResult()
    {
        // 結果より先にキックオフの変更を反映する（終わった試合は日時を変えられないので、早まったキックオフが残らなくなるため）
        var match = StoredMatch(Stored.Scheduled);
        var earlier = KickoffTime.From(_kickoff.Utc.AddHours(-2));

        var result = MatchImport.Apply(match, _season, _home, _away, State(SourceMatchStatus.Finished, earlier, 1, 0), _now);

        result.ShouldBe(new MatchImportResult(Changed: true, Discrepancy: null));
        match.Kickoff.ShouldBe(earlier);
        match.Status.ShouldBe(MatchStatus.Finished);
        match.Score.ShouldBe(Make.ScoreOf(1, 0));
    }

    [Fact]
    public void Apply_FinishedSameValues_IsUnchanged()
    {
        var match = FinishedMatch(2, 1);

        MatchImport.Apply(match, _season, _home, _away, State(SourceMatchStatus.Finished, _kickoff, 2, 1), _now)
            .ShouldBe(new MatchImportResult(Changed: false, Discrepancy: null));

        match.Score.ShouldBe(Make.ScoreOf(2, 1));
    }

    [Fact]
    public void Apply_FinishedScoreCorrected_ReplacesScore()
    {
        var match = FinishedMatch(2, 1);

        MatchImport.Apply(match, _season, _home, _away, State(SourceMatchStatus.Finished, _kickoff, 2, 2), _now)
            .ShouldBe(new MatchImportResult(Changed: true, Discrepancy: null));

        match.Status.ShouldBe(MatchStatus.Finished);
        match.Score.ShouldBe(Make.ScoreOf(2, 2));
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(2)]
    public void Apply_FinishedKickoffDiffers_KeepsKickoffAndReportsDiscrepancy(int hours)
    {
        // 終わった試合のキックオフは変えない（早まっても遅くなっても。自分で確かめて、必要なら手で直す）
        var match = FinishedMatch(2, 1);
        var source = State(SourceMatchStatus.Finished, KickoffTime.From(_kickoff.Utc.AddHours(hours)), 2, 1);

        MatchImport.Apply(match, _season, _home, _away, source, _now)
            .ShouldBe(new MatchImportResult(Changed: false, ImportErrors.FinishedKickoffDiffers));

        match.Kickoff.ShouldBe(_kickoff);
    }

    [Fact]
    public void Apply_FinishedScoreAndKickoffDiffer_CorrectsScoreAndReportsKickoff()
    {
        var match = FinishedMatch(2, 1);
        var source = State(SourceMatchStatus.Finished, KickoffTime.From(_kickoff.Utc.AddHours(-2)), 3, 1);

        MatchImport.Apply(match, _season, _home, _away, source, _now)
            .ShouldBe(new MatchImportResult(Changed: true, ImportErrors.FinishedKickoffDiffers));

        match.Kickoff.ShouldBe(_kickoff);
        match.Score.ShouldBe(Make.ScoreOf(3, 1));
    }

    [Theory]
    [InlineData(SourceMatchStatus.Scheduled, true)]
    [InlineData(SourceMatchStatus.Scheduled, false)]
    [InlineData(SourceMatchStatus.InProgress, true)]
    [InlineData(SourceMatchStatus.Postponed, true)]
    [InlineData(SourceMatchStatus.Postponed, false)]
    [InlineData(SourceMatchStatus.Suspended, true)]
    [InlineData(SourceMatchStatus.Suspended, false)]
    public void Apply_FinishedButNotFinishedInSource_ChangesNothingAndReportsDiscrepancy(SourceMatchStatus status, bool withKickoff)
    {
        var match = FinishedMatch(2, 1);

        MatchImport.Apply(match, _season, _home, _away, State(status, withKickoff ? _moved : null), _now)
            .ShouldBe(new MatchImportResult(Changed: false, ImportErrors.FinishedNotFinishedInSource));

        match.Status.ShouldBe(MatchStatus.Finished);
        match.Score.ShouldBe(Make.ScoreOf(2, 1));
        match.Kickoff.ShouldBe(_kickoff);
        match.WasSuspended.ShouldBeFalse();
    }

    [Theory]
    [InlineData("season")]
    [InlineData("swapped")]
    [InlineData("home")]
    [InlineData("away")]
    public void Apply_DifferentMatch_ChangesNothingAndReportsDiscrepancy(string difference)
    {
        // ホームとアウェイが入れ替わったまま結果を記録すると、スコアが逆になる
        var match = StoredMatch(Stored.Scheduled);
        var (season, home, away) = difference switch
        {
            "season" => (Make.SeasonOf("2027-28"), _home, _away),
            "swapped" => (_season, _away, _home),
            "home" => (_season, new TeamId(3), _away),
            _ => (_season, _home, new TeamId(3)),
        };

        MatchImport.Apply(match, season, home, away, State(SourceMatchStatus.Finished, _moved, 2, 0), _now)
            .ShouldBe(new MatchImportResult(Changed: false, ImportErrors.DifferentMatch));

        match.Status.ShouldBe(MatchStatus.Scheduled);
        match.Kickoff.ShouldBe(_kickoff);
        match.Score.ShouldBeNull();
    }

    [Fact]
    public void Apply_FinishedDifferentMatch_KeepsScore()
    {
        var match = FinishedMatch(2, 1);

        MatchImport.Apply(match, _season, _away, _home, State(SourceMatchStatus.Finished, _kickoff, 1, 2), _now)
            .ShouldBe(new MatchImportResult(Changed: false, ImportErrors.DifferentMatch));

        match.Score.ShouldBe(Make.ScoreOf(2, 1));
    }

    [Theory]
    [InlineData(SourceMatchStatus.Scheduled, MatchStatus.Scheduled, false)]
    [InlineData(SourceMatchStatus.InProgress, MatchStatus.Scheduled, false)]
    [InlineData(SourceMatchStatus.Postponed, MatchStatus.Postponed, false)]
    [InlineData(SourceMatchStatus.Suspended, MatchStatus.Postponed, true)]
    [InlineData(SourceMatchStatus.Finished, MatchStatus.Finished, false)]
    public void Create_WithKickoff_CreatesMatchInSourceState(SourceMatchStatus status, MatchStatus expectedStatus, bool expectedSuspended)
    {
        var match = MatchImport.Create(_season, _home, _away, State(status, _kickoff)).ShouldSucceed();

        match.Season.ShouldBe(_season);
        match.Kickoff.ShouldBe(_kickoff);
        match.HomeTeamId.ShouldBe(_home);
        match.AwayTeamId.ShouldBe(_away);
        match.Status.ShouldBe(expectedStatus);
        match.WasSuspended.ShouldBe(expectedSuspended);
        match.Score.ShouldBe(status == SourceMatchStatus.Finished ? Make.ScoreOf(2, 1) : null);
    }

    [Theory]
    [InlineData(SourceMatchStatus.Scheduled)]
    [InlineData(SourceMatchStatus.InProgress)]
    [InlineData(SourceMatchStatus.Postponed)]
    [InlineData(SourceMatchStatus.Suspended)]
    public void Create_WithoutKickoff_Fails(SourceMatchStatus status) =>
        MatchImport.Create(_season, _home, _away, State(status, null)).ShouldFailWith(ImportErrors.KickoffUndecided);

    [Fact]
    public void Create_SameTeams_Fails() =>
        MatchImport.Create(_season, _home, _home, State(SourceMatchStatus.Scheduled, _kickoff)).ShouldFailWith(MatchErrors.SameTeams);

    // テストごとに新しく作る（状態を変えるため）
    private static Match StoredMatch(Stored stored)
    {
        var match = Match.Schedule(_season, _kickoff, _home, _away).ShouldSucceed().WithId(10);
        switch (stored)
        {
            case Stored.Postponed:
                match.Postpone().ShouldSucceed();
                break;
            case Stored.Suspended:
                match.Suspend().ShouldSucceed();
                break;
            case Stored.SuspendedRescheduled:
                match.Suspend().ShouldSucceed();
                match.Reschedule(_kickoff).ShouldSucceed();
                break;
        }

        return match;
    }

    private static Match FinishedMatch(int homeGoals, int awayGoals)
    {
        var match = StoredMatch(Stored.Scheduled);
        match.RecordResult(Make.ScoreOf(homeGoals, awayGoals)).ShouldSucceed();
        return match;
    }

    // 終わった試合のスコアは、指定しなければ 2-1
    private static SourceMatchState State(SourceMatchStatus status, KickoffTime? kickoff, int homeGoals = 2, int awayGoals = 1) =>
        SourceMatchState.Create(status, kickoff, Make.ScoreOf(homeGoals, awayGoals), _now).ShouldSucceed();
}
