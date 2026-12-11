using VerdyForecast.Application.Common;
using VerdyForecast.Application.MatchResults;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Tests.Fakes;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Tests.MatchResults;

/// <summary>
/// 試合結果の取り込み（3-2c）。DB には、ヴェルディ、相手、ほかのチームと、取り込み済みの試合（ID 10。取得元での ID は match-10。
/// 2026-27 シーズンの12月5日 05:00 のヴェルディ 対 相手）がある。取得元から受け取る試合は SourceData で作る。
/// 試合1つの反映の決まりの組み合わせは、Domain の MatchImportTests で確かめている。
/// </summary>
public class ImportSeasonTests
{
    private static readonly Season _season = Season.Create(SourceData.Season).ShouldSucceed();
    private static readonly DateTimeOffset _kickoff = Harness.Kickoff;

    // 2026-27 シーズンの期間（日本時間の2026年7月1日0時から、2027年7月1日0時まで。終わりは含まない）
    private static readonly DateTimeOffset _seasonStart = new(2026, 7, 1, 0, 0, 0, TimeSpan.FromHours(9));
    private static readonly DateTimeOffset _seasonEnd = new(2027, 7, 1, 0, 0, 0, TimeSpan.FromHours(9));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ===== 受け取る → 原本を保存する → 形式を確かめる、と取得を試した記録 =====

    [Theory]
    [InlineData("source.unavailable")]
    [InlineData("source.quotaExceeded")]
    public async Task Stage_FetchFails_RecordsAttemptAndDoesNotImport(string code)
    {
        var harness = CreateHarness();
        var error = new[] { PortErrors.SourceUnavailable, PortErrors.SourceQuotaExceeded }.Single(e => e.Code == code);
        harness.Source.FetchError = error;
        harness.Source.Matches.Add(SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.OtherTeam, SourceData.Verdy));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, NotImported(error));
        harness.Calls.ShouldBe([FakeMatchResultSource.FetchCall, FakeFetchLog.RecordCall]);
        harness.FetchLog.Attempts.ShouldBe([new FetchAttempt(SourceData.SourceName, harness.Clock.GetUtcNow(), code)]);
        harness.RawData.Saved.ShouldBeEmpty();
        harness.Matches.Items.Count.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Stage_Success_SavesRawBeforeParsingAndRecordsSuccess()
    {
        var harness = CreateHarness();
        harness.Source.Matches.Add(SourceData.Scheduled(10, _kickoff, SourceData.Verdy, SourceData.Opponent));

        (await harness.ImportSeason().StageAsync(_season, Ct)).Outcome.ShouldBe(StageOutcome.Unchanged);

        harness.Calls.ShouldBe([FakeMatchResultSource.FetchCall, FakeRawDataStore.SaveCall, FakeMatchResultSource.ParseCall, FakeFetchLog.RecordCall]);
        harness.Source.FetchedSeasons.ShouldBe([_season]);
        harness.Source.ParsedDocuments.ShouldBe(harness.RawData.Saved);
        harness.RawData.Saved.ShouldHaveSingleItem().Source.ShouldBe(SourceData.SourceName);
        harness.FetchLog.Attempts.ShouldBe([new FetchAttempt(SourceData.SourceName, harness.Clock.GetUtcNow(), null)]);
    }

    [Fact]
    public async Task Stage_InvalidResponse_KeepsRawAndRecordsAttempt()
    {
        var harness = CreateHarness();
        harness.Source.ParseError = PortErrors.SourceInvalidResponse;

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, NotImported(PortErrors.SourceInvalidResponse));
        harness.Calls.ShouldBe([FakeMatchResultSource.FetchCall, FakeRawDataStore.SaveCall, FakeMatchResultSource.ParseCall, FakeFetchLog.RecordCall]);
        harness.RawData.Saved.ShouldHaveSingleItem();
        harness.FetchLog.Attempts.ShouldHaveSingleItem().ErrorCode.ShouldBe(PortErrors.SourceInvalidResponse.Code);
    }

    [Fact]
    public async Task Stage_RawSaveThrows_RecordsInterruptedAndRethrows()
    {
        // 取得元を呼んだので、例外で止まっても、取得を試した記録は残す
        var harness = CreateHarness();
        harness.RawData.SaveException = new IOException("保存できない（テスト）");

        await Should.ThrowAsync<IOException>(() => harness.ImportSeason().StageAsync(_season, Ct));

        harness.Calls.ShouldBe([FakeMatchResultSource.FetchCall, FakeRawDataStore.SaveCall, FakeFetchLog.RecordCall]);
        harness.FetchLog.Attempts.ShouldBe([new FetchAttempt(SourceData.SourceName, harness.Clock.GetUtcNow(), ApplicationErrors.ImportInterrupted.Code)]);
    }

    [Fact]
    public async Task Stage_ParseThrows_RecordsInterruptedAndRethrows()
    {
        var harness = CreateHarness();
        harness.Source.ParseException = new FormatException("確かめられない（テスト）");

        await Should.ThrowAsync<FormatException>(() => harness.ImportSeason().StageAsync(_season, Ct));

        harness.RawData.Saved.ShouldHaveSingleItem();
        harness.FetchLog.Attempts.ShouldHaveSingleItem().ErrorCode.ShouldBe(ApplicationErrors.ImportInterrupted.Code);
    }

    [Fact]
    public async Task Stage_DocumentFromOtherSource_KeepsRawRecordsInterruptedAndThrows()
    {
        // 設定の誤り（ほかの取得元の実装が登録されている）。受け取った原本は残すが、形式は確かめない
        var harness = CreateHarness();
        harness.Source.DocumentSource = "other-source";

        await Should.ThrowAsync<InvalidOperationException>(() => harness.ImportSeason().StageAsync(_season, Ct));

        harness.Calls.ShouldBe([FakeMatchResultSource.FetchCall, FakeRawDataStore.SaveCall, FakeFetchLog.RecordCall]);
        harness.FetchLog.Attempts.ShouldHaveSingleItem().ErrorCode.ShouldBe(ApplicationErrors.ImportInterrupted.Code);
    }

    [Fact]
    public async Task Stage_FetchThrows_RecordsInterruptedAndRethrows()
    {
        // 取得元の実装の想定外の例外（タイムアウトなど）でも、取得を試した記録は残す。原本はない
        var harness = CreateHarness();
        harness.Source.FetchException = new TimeoutException("時間切れ（テスト）");

        await Should.ThrowAsync<TimeoutException>(() => harness.ImportSeason().StageAsync(_season, Ct));

        harness.Calls.ShouldBe([FakeMatchResultSource.FetchCall, FakeFetchLog.RecordCall]);
        harness.RawData.Saved.ShouldBeEmpty();
        harness.FetchLog.Attempts.ShouldBe([new FetchAttempt(SourceData.SourceName, harness.Clock.GetUtcNow(), ApplicationErrors.ImportInterrupted.Code)]);
    }

    [Fact]
    public async Task Stage_Cancelled_RecordsAttemptAndThrows()
    {
        // 止められたとき（Functions の停止など）も、取得元を呼んだかもしれないので記録する（記録には、取り消さない token を使う）
        var harness = CreateHarness();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => harness.ImportSeason().StageAsync(_season, cancelled.Token));

        harness.Calls.ShouldBe([FakeMatchResultSource.FetchCall, FakeFetchLog.RecordCall]);
        harness.FetchLog.Attempts.ShouldHaveSingleItem().ErrorCode.ShouldBe(ApplicationErrors.ImportInterrupted.Code);
    }

    [Fact]
    public async Task Stage_NullSeason_ThrowsWithoutCallingSource()
    {
        // プログラムの誤り。取得元を呼ばない（1日の回数を使わない）ので、取得を試した記録も残らない
        var harness = CreateHarness();

        (await Should.ThrowAsync<ArgumentNullException>(() => harness.ImportSeason().StageAsync(null!, Ct))).ParamName.ShouldBe("season");

        harness.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Stage_UndefinedStatus_ThrowsBeforeChangingAnything()
    {
        // 定義されていない状態は、取得元の実装の誤り。前の試合（日時が変わる）も変えずに止め、取得を試した記録は「途中で止まった」にする
        var harness = CreateHarness();
        harness.Source.Matches.AddRange(
        [
            SourceData.Scheduled(10, _kickoff.AddHours(2), SourceData.Verdy, SourceData.Opponent),
            SourceData.WithStatus(20, _kickoff.AddDays(7), SourceData.NewTeam(1), SourceData.Verdy, (ExternalMatchStatus)99),
        ]);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.ImportSeason().StageAsync(_season, Ct));

        StoredMatch(harness).Kickoff.Utc.ShouldBe(_kickoff);
        harness.Teams.Items.Count.ShouldBe(3);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.FetchLog.Attempts.ShouldHaveSingleItem().ErrorCode.ShouldBe(ApplicationErrors.ImportInterrupted.Code);
    }

    [Fact]
    public async Task Stage_NoMatchesForImportedSeason_IsInvalidResponseAndKeepsParserRejects()
    {
        // 取り込み済みの試合があるシーズンで、試合が1つも届かないのは取得元の誤り（最後に取れた日時を進めない）。
        // 形式の確認で外した項目の説明は、原因を追えるように返す
        var harness = CreateHarness();
        harness.Source.RejectedItems.Add("項目1: 形式がおかしい（テスト）");

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, new SeasonImport(StageOutcome.Skipped, PortErrors.SourceInvalidResponse, 0, 0, 0, 0, ["項目1: 形式がおかしい（テスト）"], [], []));
        harness.FetchLog.Attempts.ShouldHaveSingleItem().ErrorCode.ShouldBe(PortErrors.SourceInvalidResponse.Code);
    }

    [Theory]
    [InlineData("otherSeason")]
    [InlineData("otherSource")]
    [InlineData("outsidePeriod")]
    public async Task Stage_OnlyMatchesOutsideImportedSeason_IsInvalidResponse(string kind)
    {
        // 届いた試合が、どれも取り込むシーズンの、設定の取得元の、シーズンの期間の中の試合でない（取得元の実装でシーズンの名前を取り違えた、
        // 前のシーズンの日程を返したなど）。試合が届かないのと同じく、形式がおかしいとみなす（最後に取れた日時を進めない）
        var harness = CreateHarness();
        harness.Source.Matches.Add(kind switch
        {
            "otherSeason" => SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.OtherTeam, SourceData.Verdy, season: "2025-26"),
            "otherSource" => SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.OtherTeam, SourceData.Verdy) with { Id = new ExternalId("other-source", "match-20") },
            _ => SourceData.Scheduled(20, _seasonStart.AddMonths(-6), SourceData.OtherTeam, SourceData.Verdy),
        });

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, NotImported(PortErrors.SourceInvalidResponse));
        harness.FetchLog.Attempts.ShouldHaveSingleItem().ErrorCode.ShouldBe(PortErrors.SourceInvalidResponse.Code);
        harness.Matches.Items.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Stage_NoMatchesForNewSeason_IsUnchanged()
    {
        // まだ日程が発表されていないシーズン
        var harness = CreateHarness();

        var import = await harness.ImportSeason().StageAsync(Season.Create("2027-28").ShouldSucceed(), Ct);

        import.Outcome.ShouldBe(StageOutcome.Unchanged);
        import.NotImportedReason.ShouldBeNull();
        harness.FetchLog.Attempts.ShouldHaveSingleItem().ErrorCode.ShouldBeNull();
    }

    // ===== 足す =====

    [Fact]
    public async Task Stage_NewTeamsAndMatches_AddsThemWithoutSaving()
    {
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        var newTeam1 = SourceData.NewTeam(1);
        var newTeam2 = SourceData.NewTeam(2);
        harness.Source.Matches.AddRange(
        [
            SourceData.Scheduled(10, _kickoff, SourceData.Verdy, SourceData.Opponent),
            SourceData.Scheduled(20, _kickoff.AddDays(7), newTeam1, SourceData.Verdy),
            SourceData.Finished(21, _kickoff.AddDays(-7), newTeam1, newTeam2, 3, 1),
            SourceData.WithStatus(22, _kickoff.AddDays(14), SourceData.OtherTeam, newTeam2, ExternalMatchStatus.Postponed),
            SourceData.WithStatus(23, _kickoff.AddDays(21), SourceData.Opponent, SourceData.OtherTeam, ExternalMatchStatus.Suspended),
        ]);

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, new SeasonImport(StageOutcome.Changed, null, 2, 0, 4, 0, [], [], []));
        var team1 = await TeamAsync(harness, newTeam1);
        var team2 = await TeamAsync(harness, newTeam2);
        team1.Name.ShouldBe(Make.NameOf("新しいチーム1"));
        team2.Name.ShouldBe(Make.NameOf("新しいチーム2"));

        var match20 = await MatchAsync(harness, 20);
        (match20.Season, match20.Kickoff.Utc, match20.HomeTeamId, match20.AwayTeamId, match20.Status)
            .ShouldBe((_season, _kickoff.AddDays(7), team1.Id, Harness.Verdy, MatchStatus.Scheduled));
        var match21 = await MatchAsync(harness, 21);
        (match21.Status, match21.Score).ShouldBe((MatchStatus.Finished, Score.Create(3, 1).ShouldSucceed()));
        (await MatchAsync(harness, 22)).Status.ShouldBe(MatchStatus.Postponed);
        var match23 = await MatchAsync(harness, 23);
        (match23.Status, match23.WasSuspended).ShouldBe((MatchStatus.Postponed, true));

        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(6);
    }

    [Fact]
    public async Task Execute_Changed_SavesOnce()
    {
        var harness = CreateHarness();
        harness.Source.Matches.Add(SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.OtherTeam, SourceData.Verdy));

        var import = await harness.ImportSeason().ExecuteAsync(_season, Ct);

        import.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_KickoffChangedOnly_SavesTheNewKickoff()
    {
        // 試合を直接変えただけでも保存する（変えた試合は、保存の時点で新しい日時になっている）
        var harness = CreateHarness();
        harness.Source.Matches.Add(SourceData.Scheduled(10, _kickoff.AddHours(2), SourceData.Verdy, SourceData.Opponent));
        DateTimeOffset? kickoffAtSave = null;
        harness.Database.OnSaving = () => kickoffAtSave = StoredMatch(harness).Kickoff.Utc;

        var import = await harness.ImportSeason().ExecuteAsync(_season, Ct);

        (import.Outcome, import.ChangedMatches).ShouldBe((StageOutcome.Changed, 1));
        harness.Database.SaveCount.ShouldBe(1);
        kickoffAtSave.ShouldBe(_kickoff.AddHours(2));
    }

    [Fact]
    public async Task Execute_SameDataAgain_IsUnchangedWithoutSave()
    {
        // 同じデータを2回取り込んでも、結果は変わらない（冪等）
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        harness.Source.Matches.AddRange(
        [
            SourceData.Finished(10, _kickoff, SourceData.Verdy, SourceData.Opponent, 2, 1),
            SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.NewTeam(1), SourceData.Verdy),
        ]);
        (await harness.ImportSeason().ExecuteAsync(_season, Ct)).Outcome.ShouldBe(StageOutcome.Changed);
        harness.ResetSaveCount();

        var import = await harness.ImportSeason().ExecuteAsync(_season, Ct);

        ShouldMatch(import, new SeasonImport(StageOutcome.Unchanged, null, 0, 0, 0, 0, [], [], []));
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.Matches.Items.Count.ShouldBe(2);
        harness.Teams.Items.Count.ShouldBe(4);
    }

    [Fact]
    public async Task Execute_NotImported_DoesNotSave()
    {
        var harness = CreateHarness();
        harness.Source.FetchError = PortErrors.SourceUnavailable;

        (await harness.ImportSeason().ExecuteAsync(_season, Ct)).Outcome.ShouldBe(StageOutcome.Skipped);

        harness.Database.SaveCount.ShouldBe(0);
    }

    // ===== 変える =====

    [Fact]
    public async Task Stage_FinishedWithEarlierKickoff_MovesKickoffThenRecordsResult()
    {
        // キックオフの変更を、結果より先に反映する（答え合わせは今のキックオフで比べるため）
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        harness.Source.Matches.Add(SourceData.Finished(10, _kickoff.AddHours(-1), SourceData.Verdy, SourceData.Opponent, 2, 1));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        (import.Outcome, import.ChangedMatches, import.Discrepancies.Count).ShouldBe((StageOutcome.Changed, 1, 0));
        var match = StoredMatch(harness);
        (match.Kickoff.Utc, match.Status, match.Score).ShouldBe((_kickoff.AddHours(-1), MatchStatus.Finished, Score.Create(2, 1).ShouldSucceed()));
    }

    [Fact]
    public async Task Stage_PostponedMatchFinishedWithSameKickoff_RecordsResult()
    {
        // 延期として取り込んだあと（中断を延期と返す取得元など）、同じ日時のまま終わったと届いた
        var harness = CreateHarness();
        StoredMatch(harness).Postpone().ShouldSucceed();
        harness.SetClockToKickoff(3 * 3600);
        harness.Source.Matches.Add(SourceData.Finished(10, _kickoff, SourceData.Verdy, SourceData.Opponent, 0, 0));

        await harness.ImportSeason().StageAsync(_season, Ct);

        (StoredMatch(harness).Status, StoredMatch(harness).Score).ShouldBe((MatchStatus.Finished, Score.Create(0, 0).ShouldSucceed()));
    }

    [Fact]
    public async Task Stage_SuspendedWithoutNewDate_SuspendsMatch()
    {
        var harness = CreateHarness();
        harness.SetClockToKickoff(3600);
        harness.Source.Matches.Add(SourceData.WithStatus(10, null, SourceData.Verdy, SourceData.Opponent, ExternalMatchStatus.Suspended));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        import.ChangedMatches.ShouldBe(1);
        (StoredMatch(harness).Status, StoredMatch(harness).WasSuspended, StoredMatch(harness).Kickoff.Utc)
            .ShouldBe((MatchStatus.Postponed, true, _kickoff));
    }

    // ===== チームの名前 =====

    [Fact]
    public async Task Stage_TeamRenamedInSource_RenamesOnce()
    {
        // 取り込み済みの試合（ID 10）を通して名前を変える。同じ名前で2つ目の試合に出てきても、変えたのは1回
        var harness = CreateHarness();
        var renamed = SourceData.Verdy with { Name = "東京ヴェルディ" };
        harness.Source.Matches.AddRange(
        [
            SourceData.Scheduled(10, _kickoff, renamed, SourceData.Opponent),
            SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.OtherTeam, renamed),
        ]);

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        (import.Outcome, import.RenamedTeams, import.AddedMatches).ShouldBe((StageOutcome.Changed, 1, 1));
        (await harness.Teams.FindAsync(Harness.Verdy, Ct)).ShouldNotBeNull().Name.ShouldBe(Make.NameOf("東京ヴェルディ"));
    }

    [Fact]
    public async Task Execute_TeamRenamedOnly_SavesNewName()
    {
        // 名前を変えただけ（試合は変わらない）でも、保存する。チームを直接変えるので、保存の時点の名前を確かめる
        var harness = CreateHarness();
        harness.Source.Matches.Add(SourceData.Scheduled(10, _kickoff, SourceData.Verdy with { Name = "東京ヴェルディ" }, SourceData.Opponent));
        Name? nameAtSave = null;
        harness.Database.OnSaving = () => nameAtSave = harness.Teams.Items.Single(t => t.Id == Harness.Verdy).Name;

        var import = await harness.ImportSeason().ExecuteAsync(_season, Ct);

        (import.Outcome, import.RenamedTeams, import.ChangedMatches, import.AddedMatches).ShouldBe((StageOutcome.Changed, 1, 0, 0));
        harness.Database.SaveCount.ShouldBe(1);
        nameAtSave.ShouldBe(Make.NameOf("東京ヴェルディ"));
    }

    [Fact]
    public async Task Stage_TeamNamesWithInvisibleCharacters_AreImportedAsTheyAre()
    {
        // 画面 S6 の名前の文字の決まり（MasterText）は、取り込んだチーム名には使わない（試合を取り込めなくならないように。作業指示書 3-2e、3-3）。
        // 前からあるチームの名前の変更と、新しい試合（ID 20）の新しい2チームの名前を、どちらも取得元のままにする
        var harness = CreateHarness();
        var opponent = SourceData.Opponent with { Name = "相手の" + (char)0x200B + "チーム" };
        var newHome = SourceData.NewTeam(1) with { Name = "新しい" + (char)0x200B + "チーム1" };
        var newAway = SourceData.NewTeam(2) with { Name = "新しい" + (char)0x0007 + "チーム2" };
        harness.Source.Matches.AddRange([
            SourceData.Scheduled(10, _kickoff, SourceData.Verdy, opponent),
            SourceData.Scheduled(20, _kickoff.AddDays(7), newHome, newAway),
        ]);

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, new SeasonImport(StageOutcome.Changed, null, 2, 1, 1, 0, [], [], []));
        (await TeamAsync(harness, opponent)).Name.Value.ShouldBe(opponent.Name);
        (await TeamAsync(harness, newHome)).Name.Value.ShouldBe(newHome.Name);
        (await TeamAsync(harness, newAway)).Name.Value.ShouldBe(newAway.Name);
    }

    [Fact]
    public async Task Stage_ExistingTeamRenamedThroughNewMatch_Renames()
    {
        // 新しい試合（ID 20）に出てくる、前からあるチームの名前も、取得元に合わせる
        var harness = CreateHarness();
        harness.Source.Matches.Add(SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.OtherTeam with { Name = "別のチーム" }, SourceData.Verdy));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        (import.AddedMatches, import.RenamedTeams, import.AddedTeams).ShouldBe((1, 1, 0));
        (await harness.Teams.FindAsync(Harness.OtherTeam, Ct)).ShouldNotBeNull().Name.ShouldBe(Make.NameOf("別のチーム"));
    }

    [Fact]
    public async Task Stage_UnusableNameForExistingTeamInNewMatch_AddsMatchAndKeepsName()
    {
        // 前からあるチームの名前が使えないだけなら、試合は足して、名前は変えずに食い違いとして返す
        var harness = CreateHarness();
        harness.Source.Matches.Add(SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.OtherTeam with { Name = "" }, SourceData.Verdy));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, new SeasonImport(StageOutcome.Changed, null, 0, 0, 1, 0, [], [], [new ImportIssue(SourceData.MatchId(20), CommonErrors.NameRequired)]));
        (await harness.Teams.FindAsync(Harness.OtherTeam, Ct)).ShouldNotBeNull().Name.ShouldBe(Make.NameOf("ほかのチーム"));
    }

    [Fact]
    public async Task Stage_SameTeamRenamedTwiceDifferently_CountsOnceAndKeepsLastName()
    {
        // 取得元の中で名前がそろっていなくても、名前を変えたチームは1つと数える（あとの試合の名前になる）
        var harness = CreateHarness();
        harness.Source.Matches.AddRange(
        [
            SourceData.Scheduled(10, _kickoff, SourceData.Verdy with { Name = "東京ヴェルディ" }, SourceData.Opponent),
            SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.OtherTeam, SourceData.Verdy with { Name = "ヴェルディ東京" }),
        ]);

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        import.RenamedTeams.ShouldBe(1);
        (await harness.Teams.FindAsync(Harness.Verdy, Ct)).ShouldNotBeNull().Name.ShouldBe(Make.NameOf("ヴェルディ東京"));
    }

    [Fact]
    public async Task Stage_UnusableNameForExistingTeam_KeepsNameAndReportsDiscrepancy()
    {
        // 取得元の名前が空なら、名前は変えない。試合の変更（日時）は反映する
        var harness = CreateHarness();
        harness.Source.Matches.Add(SourceData.Scheduled(10, _kickoff.AddHours(1), SourceData.Verdy with { Name = " " }, SourceData.Opponent));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        import.Discrepancies.ShouldBe([new ImportIssue(SourceData.MatchId(10), CommonErrors.NameRequired)]);
        (import.ChangedMatches, import.RenamedTeams).ShouldBe((1, 0));
        (await harness.Teams.FindAsync(Harness.Verdy, Ct)).ShouldNotBeNull().Name.ShouldBe(Make.NameOf("ヴェルディ"));
    }

    // ===== 取り込まない試合 =====

    [Theory]
    [InlineData("other")]
    [InlineData("otherSourceMatch")]
    [InlineData("otherSourceHome")]
    [InlineData("otherSourceAway")]
    [InlineData("invalidSeason")]
    [InlineData("otherSeason")]
    [InlineData("kickoffBeforeSeason")]
    [InlineData("kickoffAfterSeason")]
    [InlineData("finishedBeforeSeason")]
    [InlineData("negativeGoals")]
    [InlineData("tooManyGoals")]
    [InlineData("missingGoal")]
    [InlineData("finishedWithoutKickoff")]
    [InlineData("finishedAtNow")]
    [InlineData("newWithoutKickoff")]
    [InlineData("sameTeams")]
    [InlineData("unusableNewTeamName")]
    [InlineData("unusableNewAwayTeamName")]
    public async Task Stage_UnusableItem_IsRejectedWithoutAnyChange(string kind)
    {
        // 時計はキックオフの3時間後。どれも、新しいチーム1が出る試合（ID 20）。変える前に確かめるので、チームも足さず、
        // 取得元で名前が変わっているヴェルディの名前も変えない。取り込むシーズンの試合が1つは届くように、取り込み済みの試合（ID 10）も、
        // 変わらない値で入れる
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        var now = harness.Clock.GetUtcNow();
        var team = SourceData.NewTeam(1);
        var verdy = SourceData.Verdy with { Name = "東京ヴェルディ" };
        var past = _kickoff.AddDays(-7);
        var otherSource = new ExternalId("other-source", "x");
        var (item, expected) = kind switch
        {
            "other" => (SourceData.WithStatus(20, past, team, verdy, ExternalMatchStatus.Other), ApplicationErrors.ImportUnsupportedStatus),
            "otherSourceMatch" => (SourceData.Scheduled(20, past, team, verdy) with { Id = new ExternalId("other-source", "match-20") }, ApplicationErrors.ImportOtherSource),
            "otherSourceHome" => (SourceData.Scheduled(20, past, team with { Id = otherSource }, verdy), ApplicationErrors.ImportOtherSource),
            "otherSourceAway" => (SourceData.Scheduled(20, past, team, verdy with { Id = otherSource }), ApplicationErrors.ImportOtherSource),
            "invalidSeason" => (SourceData.Scheduled(20, past, team, verdy, season: "2026/27"), MatchErrors.InvalidSeason),
            "otherSeason" => (SourceData.Scheduled(20, past, team, verdy, season: "2025-26"), ApplicationErrors.ImportOtherSeason),
            "kickoffBeforeSeason" => (SourceData.Scheduled(20, _seasonStart.AddTicks(-1), team, verdy), ImportErrors.KickoffOutsideSeason),
            "kickoffAfterSeason" => (SourceData.Scheduled(20, _seasonEnd, team, verdy), ImportErrors.KickoffOutsideSeason),
            "finishedBeforeSeason" => (SourceData.Finished(20, _seasonStart.AddMonths(-2), team, verdy, 1, 0), ImportErrors.KickoffOutsideSeason),
            "negativeGoals" => (SourceData.Finished(20, past, team, verdy, -1, 0), MatchErrors.NegativeGoals),
            "tooManyGoals" => (SourceData.Finished(20, past, team, verdy, 21, 0), MatchErrors.TooManyGoals),
            "missingGoal" => (SourceData.Finished(20, past, team, verdy, 1, null), ImportErrors.FinishedWithoutScore),
            "finishedWithoutKickoff" => (SourceData.Finished(20, null, team, verdy, 1, 0), ImportErrors.FinishedWithoutKickoff),
            "finishedAtNow" => (SourceData.Finished(20, now, team, verdy, 1, 0), ImportErrors.FinishedBeforeKickoff),
            "newWithoutKickoff" => (SourceData.WithStatus(20, null, team, verdy, ExternalMatchStatus.Postponed), ImportErrors.KickoffUndecided),
            "sameTeams" => (SourceData.Scheduled(20, past, team, team), MatchErrors.SameTeams),
            "unusableNewTeamName" => (SourceData.Scheduled(20, past, team with { Name = "" }, verdy), CommonErrors.NameRequired),
            _ => (SourceData.Scheduled(20, past, team, SourceData.NewTeam(2) with { Name = "" }), CommonErrors.NameRequired),
        };
        harness.Source.Matches.AddRange([item, SourceData.Scheduled(10, _kickoff, SourceData.Verdy, SourceData.Opponent)]);

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, new SeasonImport(StageOutcome.Unchanged, null, 0, 0, 0, 0, [], [new ImportIssue(item.Id, expected)], []));
        harness.Matches.Items.Count.ShouldBe(1);
        harness.Teams.Items.Count.ShouldBe(3);
        (await harness.Teams.FindAsync(Harness.Verdy, Ct)).ShouldNotBeNull().Name.ShouldBe(Make.NameOf("ヴェルディ"));
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Stage_RejectedItems_DoNotStopOtherItems()
    {
        var harness = CreateHarness();
        harness.Source.RejectedItems.Add("項目2: 得点が数値ではない（テスト）");
        harness.Source.Matches.AddRange(
        [
            SourceData.WithStatus(20, _kickoff.AddDays(7), SourceData.OtherTeam, SourceData.Verdy, ExternalMatchStatus.Other),
            SourceData.Scheduled(21, _kickoff.AddDays(14), SourceData.Verdy, SourceData.OtherTeam),
        ]);

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, new SeasonImport(
                StageOutcome.Changed,
                null,
                0,
                0,
                1,
                0,
                ["項目2: 得点が数値ではない（テスト）"],
                [new ImportIssue(SourceData.MatchId(20), ApplicationErrors.ImportUnsupportedStatus)],
                []));
        (await MatchAsync(harness, 21)).AwayTeamId.ShouldBe(Harness.OtherTeam);
    }

    // ===== 取り込み済みの試合との食い違い =====

    [Theory]
    [InlineData("swapped")]
    [InlineData("otherHome")]
    [InlineData("newAway")]
    [InlineData("otherSeason")]
    public async Task Stage_ExistingMatchBecameDifferentMatch_ChangesNothingAndReportsDiscrepancy(string kind)
    {
        // ホームとアウェイが入れ替わったまま結果を記録すると、スコアが逆になる。チームの名前も変えない
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        var renamedVerdy = SourceData.Verdy with { Name = "東京ヴェルディ" };
        var (item, season) = kind switch
        {
            "swapped" => (SourceData.Finished(10, _kickoff, SourceData.Opponent, renamedVerdy, 2, 0), _season),
            "otherHome" => (SourceData.Finished(10, _kickoff, SourceData.OtherTeam, SourceData.Opponent, 2, 0), _season),
            "newAway" => (SourceData.Finished(10, _kickoff, renamedVerdy, SourceData.NewTeam(1), 2, 0), _season),
            // 別のシーズンの試合は、そのシーズンの期間のキックオフで届く（期間の外なら、ここまで来ずに取り込まない）
            _ => (SourceData.Scheduled(10, _kickoff.AddYears(1), renamedVerdy, SourceData.Opponent, season: "2027-28"), Season.Create("2027-28").ShouldSucceed()),
        };
        harness.Source.Matches.Add(item);

        var import = await harness.ImportSeason().StageAsync(season, Ct);

        ShouldMatch(import, new SeasonImport(StageOutcome.Unchanged, null, 0, 0, 0, 0, [], [], [new ImportIssue(SourceData.MatchId(10), ImportErrors.DifferentMatch)]));
        var match = StoredMatch(harness);
        (match.Status, match.Score, match.Kickoff.Utc).ShouldBe((MatchStatus.Scheduled, null, _kickoff));
        (await harness.Teams.FindAsync(Harness.Verdy, Ct)).ShouldNotBeNull().Name.ShouldBe(Make.NameOf("ヴェルディ"));
        harness.Teams.Items.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Stage_ExistingMatchMovedOutsideSeason_IsRejectedWithoutChange()
    {
        // 取り込み済みの試合でも、シーズンの期間の外に動いたと届いたら、日程の日時の誤りとみなして変えない（脅威モデルの T15）。
        // 取り込むシーズンの試合が1つは届くように、期間の中の新しい試合（ID 20）も入れる
        var harness = CreateHarness();
        harness.Source.Matches.AddRange(
        [
            SourceData.Scheduled(10, _seasonEnd, SourceData.Verdy, SourceData.Opponent),
            SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.OtherTeam, SourceData.Verdy),
        ]);

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, new SeasonImport(StageOutcome.Changed, null, 0, 0, 1, 0, [], [new ImportIssue(SourceData.MatchId(10), ImportErrors.KickoffOutsideSeason)], []));
        (StoredMatch(harness).Status, StoredMatch(harness).Kickoff.Utc).ShouldBe((MatchStatus.Scheduled, _kickoff));
    }

    [Fact]
    public async Task Stage_FinishedMatchMovedOutsideSeason_IsRejectedNotDiscrepancy()
    {
        // 終わった試合でも、期間の外の日時で届いたら、日時の食い違い（FinishedKickoffDiffers）ではなく、取り込まなかった試合に入れる
        // （スコアの訂正も反映しない）。取り込むシーズンの試合が1つは届くように、期間の中の新しい試合（ID 20）も入れる
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        StoredMatch(harness).RecordResult(Score.Create(2, 1).ShouldSucceed()).ShouldSucceed();
        harness.Source.Matches.AddRange(
        [
            SourceData.Finished(10, _seasonStart.AddTicks(-1), SourceData.Verdy, SourceData.Opponent, 3, 1),
            SourceData.Scheduled(20, _kickoff.AddDays(7), SourceData.OtherTeam, SourceData.Verdy),
        ]);

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, new SeasonImport(StageOutcome.Changed, null, 0, 0, 1, 0, [], [new ImportIssue(SourceData.MatchId(10), ImportErrors.KickoffOutsideSeason)], []));
        (StoredMatch(harness).Kickoff.Utc, StoredMatch(harness).Score).ShouldBe((_kickoff, Score.Create(2, 1).ShouldSucceed()));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(3 * 3600, false)]
    public async Task Stage_ScheduledMatchMovedLater_MovesOnlyBeforeKickoff(int secondsFromKickoff, bool expectedMoved)
    {
        // キックオフを過ぎた予定の試合が、延期や中断にならずに後ろに動いたと届いたら、日時を変えずに食い違いとして返す
        // （予想を入れ直せる状態に戻さないため。脅威モデルの T33。キックオフちょうどは過ぎたとみなす）
        var harness = CreateHarness();
        harness.SetClockToKickoff(secondsFromKickoff);
        harness.Source.Matches.Add(SourceData.Scheduled(10, _kickoff.AddDays(2), SourceData.Verdy, SourceData.Opponent));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, expectedMoved
            ? new SeasonImport(StageOutcome.Changed, null, 0, 0, 0, 1, [], [], [])
            : new SeasonImport(StageOutcome.Unchanged, null, 0, 0, 0, 0, [], [], [new ImportIssue(SourceData.MatchId(10), ImportErrors.KickoffMovedLaterAfterKickoff)]));
        (StoredMatch(harness).Status, StoredMatch(harness).Kickoff.Utc).ShouldBe((MatchStatus.Scheduled, expectedMoved ? _kickoff.AddDays(2) : _kickoff));
    }

    [Theory]
    [InlineData(ExternalMatchStatus.Scheduled)]
    [InlineData(ExternalMatchStatus.InProgress)]
    public async Task Stage_ScheduledMatchUndecidedAfterKickoff_KeepsKickoffAndReportsDiscrepancy(ExternalMatchStatus status)
    {
        // キックオフを過ぎてから、延期や中断にならずに日時が決まっていない（null）と届いても、延期にしない
        // （延期にすると、次の取り込みで後ろの日時に決め直されて、取得元が延期と言わないまま、予想を入れ直せる状態に戻るため。T33）
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        harness.Source.Matches.Add(SourceData.WithStatus(10, null, SourceData.Verdy, SourceData.Opponent, status));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        ShouldMatch(import, new SeasonImport(StageOutcome.Unchanged, null, 0, 0, 0, 0, [], [], [new ImportIssue(SourceData.MatchId(10), ImportErrors.KickoffMovedLaterAfterKickoff)]));
        (StoredMatch(harness).Status, StoredMatch(harness).Kickoff.Utc).ShouldBe((MatchStatus.Scheduled, _kickoff));
    }

    [Fact]
    public async Task Stage_KickoffPassesDuringFetch_TreatsKickoffAsPassed()
    {
        // 取得を始めたときはキックオフの前でも、受け取ったときに過ぎていれば、過ぎたとみなす
        // （取得にかかった時間（タイムアウトとリトライ）の分、守りが外れないように。T33）。取得を試した日時は、受け取る前の日時
        var harness = CreateHarness();
        harness.SetClockToKickoff(-10);
        harness.Source.OnFetch = () => harness.Clock.Advance(TimeSpan.FromSeconds(20));
        harness.Source.Matches.Add(SourceData.Scheduled(10, _kickoff.AddDays(2), SourceData.Verdy, SourceData.Opponent));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        import.Discrepancies.ShouldBe([new ImportIssue(SourceData.MatchId(10), ImportErrors.KickoffMovedLaterAfterKickoff)]);
        StoredMatch(harness).Kickoff.Utc.ShouldBe(_kickoff);
        harness.FetchLog.Attempts.ShouldHaveSingleItem().AttemptedAt.ShouldBe(_kickoff.AddSeconds(-10));
    }

    [Fact]
    public async Task Stage_ScheduledMatchPostponedAfterKickoff_MovesThroughPostponed()
    {
        // 延期を通って決め直すのは、キックオフを過ぎていても止めない（延期と届いた回で延期にし、次の回で新しい日時に決め直す）
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        harness.Source.Matches.Add(SourceData.WithStatus(10, null, SourceData.Verdy, SourceData.Opponent, ExternalMatchStatus.Postponed));
        (await harness.ImportSeason().StageAsync(_season, Ct)).ChangedMatches.ShouldBe(1);
        harness.Source.Matches.Clear();
        harness.Source.Matches.Add(SourceData.Scheduled(10, _kickoff.AddDays(2), SourceData.Verdy, SourceData.Opponent));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        (import.ChangedMatches, import.Discrepancies.Count).ShouldBe((1, 0));
        (StoredMatch(harness).Status, StoredMatch(harness).Kickoff.Utc).ShouldBe((MatchStatus.Scheduled, _kickoff.AddDays(2)));
    }

    [Fact]
    public async Task Stage_FinishedMatchWithDifferentKickoff_KeepsKickoffAndReportsDiscrepancy()
    {
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        StoredMatch(harness).RecordResult(Score.Create(2, 1).ShouldSucceed()).ShouldSucceed();
        harness.Source.Matches.Add(SourceData.Finished(10, _kickoff.AddHours(-2), SourceData.Verdy, SourceData.Opponent, 2, 1));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        import.Outcome.ShouldBe(StageOutcome.Unchanged);
        import.Discrepancies.ShouldBe([new ImportIssue(SourceData.MatchId(10), ImportErrors.FinishedKickoffDiffers)]);
        StoredMatch(harness).Kickoff.Utc.ShouldBe(_kickoff);
    }

    [Fact]
    public async Task Stage_FinishedMatchScoreCorrected_ReplacesScore()
    {
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        StoredMatch(harness).RecordResult(Score.Create(2, 1).ShouldSucceed()).ShouldSucceed();
        harness.Source.Matches.Add(SourceData.Finished(10, _kickoff, SourceData.Verdy, SourceData.Opponent, 2, 2));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        (import.Outcome, import.ChangedMatches, import.Discrepancies.Count).ShouldBe((StageOutcome.Changed, 1, 0));
        StoredMatch(harness).Score.ShouldBe(Score.Create(2, 2).ShouldSucceed());
    }

    [Fact]
    public async Task Stage_FinishedMatchNotFinishedInSource_KeepsResultAndReportsDiscrepancy()
    {
        var harness = CreateHarness();
        harness.SetClockToKickoff(3 * 3600);
        StoredMatch(harness).RecordResult(Score.Create(2, 1).ShouldSucceed()).ShouldSucceed();
        harness.Source.Matches.Add(SourceData.WithStatus(10, _kickoff, SourceData.Verdy, SourceData.Opponent, ExternalMatchStatus.Postponed));

        var import = await harness.ImportSeason().StageAsync(_season, Ct);

        import.Discrepancies.ShouldBe([new ImportIssue(SourceData.MatchId(10), ImportErrors.FinishedNotFinishedInSource)]);
        (StoredMatch(harness).Status, StoredMatch(harness).Score).ShouldBe((MatchStatus.Finished, Score.Create(2, 1).ShouldSucceed()));
    }

    private static Harness CreateHarness()
    {
        var harness = new Harness();
        var match = Match.Schedule(_season, KickoffTime.From(_kickoff), Harness.Verdy, Harness.Opponent).ShouldSucceed().WithId(10);
        harness.Matches.Seed(match, SourceData.MatchId(10));
        return harness;
    }

    private static Match StoredMatch(Harness harness) => harness.Matches.Items.Single(m => m.Id.Value == 10);

    private static async Task<Match> MatchAsync(Harness harness, int sourceId) =>
        (await harness.Matches.FindByExternalIdAsync(SourceData.MatchId(sourceId), Ct)).ShouldNotBeNull();

    private static async Task<Team> TeamAsync(Harness harness, ExternalTeam team) =>
        (await harness.Teams.FindByExternalIdAsync(team.Id, Ct)).ShouldNotBeNull();

    private static SeasonImport NotImported(DomainError reason) => new(StageOutcome.Skipped, reason, 0, 0, 0, 0, [], [], []);

    // 一覧は中身で比べる（record の既定の比べ方では、一覧は参照で比べるため）
    private static void ShouldMatch(SeasonImport actual, SeasonImport expected)
    {
        (actual.Outcome, actual.NotImportedReason, actual.AddedTeams, actual.RenamedTeams, actual.AddedMatches, actual.ChangedMatches)
            .ShouldBe((expected.Outcome, expected.NotImportedReason, expected.AddedTeams, expected.RenamedTeams, expected.AddedMatches, expected.ChangedMatches));
        actual.ParserRejectedItems.ShouldBe(expected.ParserRejectedItems);
        actual.RejectedItems.ShouldBe(expected.RejectedItems);
        actual.Discrepancies.ShouldBe(expected.Discrepancies);
    }
}
