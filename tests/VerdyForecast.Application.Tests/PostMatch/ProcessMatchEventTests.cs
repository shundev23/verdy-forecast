using VerdyForecast.Application.Common;
using VerdyForecast.Application.Forecasts;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.PostMatch;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Application.Tests.PostMatch;

/// <summary>
/// 試合後の処理のメッセージ（3-2c-2）。準備では、ScheduleScenario と同じ形の 2026-27 シーズン（取得元での ID は match-1、2、10、11）を
/// SyncSeason で取り込み済みにする。取得元では、12月5日の試合（match-10、ヴェルディ 対 相手）が 2-1 で終わったことにする。
/// タイマーの回の時刻（メッセージの日時）は、そのキックオフの3時間後。処理するときの時計は、その1分後（キューで待った時間）にして、
/// メッセージの日時と、処理する時刻を取り違えたら分かるようにする。
/// </summary>
public class ProcessMatchEventTests
{
    // 次のメッセージの ID は、作り方を変えると、キューに残ったメッセージの二重処理を防げなくなるので、値を固定する
    // （SHA-256 の名前ベースの ID を、実装とは別に計算した値）
    private static readonly Guid _matchFinishedId = new("d3b07384-d9a7-4e3b-8c1f-2a6f0e4b5c61");
    private static readonly Guid _resultImportedId = new("1b3b7885-455c-822d-9731-0bef5d5424f5");
    private static readonly Guid _ratingsRecalculatedId = new("68efdfcc-9249-876f-83e7-cf912ce6e7dd");
    private static readonly Season _season = Season.Create(SourceData.Season).ShouldSucceed();
    private static readonly DateTimeOffset _roundTime = Harness.Kickoff.AddHours(3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ===== メッセージの確かめ =====

    [Fact]
    public async Task Execute_NullMessage_Throws()
    {
        var harness = await CreateHarnessAsync();

        (await Should.ThrowAsync<ArgumentNullException>(() => harness.ProcessMatchEvent().ExecuteAsync(null!, Ct))).ParamName.ShouldBe("message");
    }

    [Fact]
    public async Task Execute_UndefinedType_ThrowsBeforeAnything()
    {
        var harness = await CreateHarnessAsync();
        var message = MatchFinished(harness) with { Type = (MatchEventType)99 };

        (await Should.ThrowAsync<ArgumentOutOfRangeException>(() => harness.ProcessMatchEvent().ExecuteAsync(message, Ct))).ParamName.ShouldBe("message");

        ShouldHaveDoneNothing(harness);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("time")]
    public async Task Execute_EmptyIdOrDefaultTime_ThrowsBeforeAnything(string missing)
    {
        // 空の ID のままだと、最初のメッセージだけが処理済みになり、既定の日時のままだと、どの取得もこの回の取得になってしまう
        var harness = await CreateHarnessAsync();
        var message = missing == "id" ? MatchFinished(harness) with { MessageId = Guid.Empty } : MatchFinished(harness) with { OccurredAt = default };

        (await Should.ThrowAsync<ArgumentException>(() => harness.ProcessMatchEvent().ExecuteAsync(message, Ct))).ParamName.ShouldBe("message");

        ShouldHaveDoneNothing(harness);
    }

    // ===== MatchFinished =====

    [Fact]
    public async Task MatchFinished_ImportsAndSendsResultImportedAfterOneSave()
    {
        var harness = await CreateHarnessAsync();
        var message = MatchFinished(harness);

        // 取り込みは試合を直接変えるので、保存の時点で結果が入っていることを確かめる（保存のあとに変えても、本番の DB には残らない）
        (MatchStatus, Score?)? atSave = null;
        harness.Database.OnSaving = () => atSave = (Match10(harness).Status, Match10(harness).Score);

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed();

        processing.Outcome.ShouldBe(MatchEventOutcome.Processed);
        processing.Import.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        processing.RequestedMatchFinished.ShouldBe(true);
        atSave.ShouldBe((MatchStatus.Finished, Score.Create(2, 1).ShouldSucceed()));
        harness.Source.FetchedSeasons.ShouldBe([_season]);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.ProcessedMessages.Saved.ShouldBe([_matchFinishedId]);

        // 次のメッセージは、保存してから送る（ID は受け取ったメッセージの ID と次の段階から決まる値。日時は、受け取ったメッセージの日時ではなく、送った時刻）
        var expected = new MatchEventMessage(_resultImportedId, MatchEventType.ResultImported, Match10(harness).Id, harness.Clock.GetUtcNow());
        harness.Publisher.Published.ShouldBe([(expected, 1)]);
        processing.Sent.ShouldBe(expected);
    }

    [Fact]
    public async Task MatchFinished_AlreadyFinishedInDb_DoesNotCallSource()
    {
        // ほかのメッセージの取り込みで、もう終わっていた。取得元を呼ばずに、処理済みにして次へ進める
        var harness = await CreateHarnessAsync();
        Match10(harness).RecordResult(Score.Create(2, 1).ShouldSucceed()).ShouldSucceed();

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(MatchFinished(harness), Ct)).ShouldSucceed();

        (processing.Outcome, processing.RequestedMatchFinished, processing.Import).ShouldBe((MatchEventOutcome.Processed, true, null));
        harness.Calls.ShouldBeEmpty();
        harness.Database.SaveCount.ShouldBe(1);
        harness.ProcessedMessages.Saved.ShouldBe([_matchFinishedId]);
        harness.Publisher.Published.Select(p => p.Message.MessageId).ShouldBe([_resultImportedId]);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public async Task MatchFinished_AroundRoundTime_CallsSourceOnlyIfNotTriedThisRound(int ticksFromRound, bool expectCall)
    {
        // その回（メッセージの日時）以後に試した記録があれば、取得元を呼ばない（1日の回数を守るため）。処理する時刻（1分後）ではなく、
        // メッセージの日時と比べる（処理する時刻と比べると、キューで待つあいだに、同じ回のメッセージがどれも取得元を呼んでしまう）
        var harness = await CreateHarnessAsync();
        var message = MatchFinished(harness);
        var attempt = new FetchAttempt(SourceData.SourceName, message.OccurredAt.AddTicks(ticksFromRound), ErrorCode: null);
        harness.FetchLog.Attempts.Add(attempt);

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed();

        if (expectCall)
        {
            processing.Outcome.ShouldBe(MatchEventOutcome.Processed);
            harness.Source.FetchedSeasons.ShouldBe([_season]);
            return;
        }

        (processing.Outcome, processing.RoundAttempt).ShouldBe((MatchEventOutcome.FetchedThisRound, attempt));
        ShouldHaveSavedAndSentNothing(harness);
    }

    [Fact]
    public async Task MatchFinished_NeverTriedThisSource_CallsSource()
    {
        // その取得元で一度も試していない（取得元を差し替えた直後など）。この回の取得はないので、取得元を呼ぶ
        var harness = await CreateHarnessAsync();
        harness.FetchLog.Attempts.Clear();

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(MatchFinished(harness), Ct)).ShouldSucceed();

        processing.Outcome.ShouldBe(MatchEventOutcome.Processed);
        harness.Source.FetchedSeasons.ShouldBe([_season]);
    }

    [Theory]
    [InlineData("parse")]
    [InlineData("rawSave")]
    [InlineData("cancel")]
    public async Task MatchFinished_FailsAfterAttemptRecorded_ThrowsAndRedeliveryWaitsForNextRound(string failure)
    {
        // 取得を試した記録が残ったあとの失敗（形式の確認の例外、原本の保存の例外、取得中の取り消し）。例外のまま、何も保存も送りもしない
        // （「取り込まなかった」の警告ではなく、例外のログで気づく）。届き直しても、同じ回では取得元を呼ばず、次の回で取り直す
        var harness = await CreateHarnessAsync();
        Exception thrown = failure switch
        {
            "parse" => new FormatException("形式を確かめられない（テスト）"),
            "rawSave" => new IOException("原本を保存できない（テスト）"),
            _ => new OperationCanceledException("止められた（テスト）"),
        };
        switch (failure)
        {
            case "parse":
                harness.Source.ParseException = thrown;
                break;
            case "rawSave":
                harness.RawData.SaveException = thrown;
                break;
            default:
                harness.Source.FetchException = thrown;
                break;
        }

        var message = MatchFinished(harness);

        (await Record.ExceptionAsync(() => harness.ProcessMatchEvent().ExecuteAsync(message, Ct))).ShouldBeSameAs(thrown);

        ShouldHaveSavedAndSentNothing(harness);
        harness.FetchLog.Attempts.Where(a => a.AttemptedAt >= message.OccurredAt).ShouldHaveSingleItem()
            .ErrorCode.ShouldBe(ApplicationErrors.ImportInterrupted.Code);

        // 届き直したときは、本番では DB が保存の前の状態に戻っているので、準備し直した状態に、すぐに保存される取得の記録だけを持ち越す
        var redelivered = await CreateHarnessAsync();
        redelivered.FetchLog.Attempts.AddRange(harness.FetchLog.Attempts.Where(a => a.AttemptedAt >= message.OccurredAt));

        (await redelivered.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed().Outcome.ShouldBe(MatchEventOutcome.FetchedThisRound);

        redelivered.Source.FetchedSeasons.ShouldBeEmpty();
        ShouldHaveSavedAndSentNothing(redelivered);
    }

    [Fact]
    public async Task MatchFinished_FailedAttemptThisRound_DoesNotCallSourceAgain()
    {
        // その回の取得が失敗していても、同じ回では呼び直さない（失敗は、取得した側が警告にしている）
        var harness = await CreateHarnessAsync();
        var message = MatchFinished(harness);
        harness.FetchLog.Attempts.Add(new FetchAttempt(SourceData.SourceName, message.OccurredAt.AddSeconds(1), PortErrors.SourceUnavailable.Code));

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed();

        processing.Outcome.ShouldBe(MatchEventOutcome.FetchedThisRound);
        ShouldHaveSavedAndSentNothing(harness);
    }

    [Fact]
    public async Task MatchFinished_SeveralMessagesInOneRound_CallSourceOnce()
    {
        // 同じ回に3つ: match-10（取得元では終わった）、match-11（まだ）、もう一度 match-10（別のメッセージ）
        var harness = await CreateHarnessAsync();
        var first = MatchFinished(harness);
        var second = first with { MessageId = Guid.Parse("00000000-0000-0000-0000-000000000002"), MatchId = MatchIdOf(harness, 11) };
        var third = first with { MessageId = Guid.Parse("00000000-0000-0000-0000-000000000003") };

        var outcomes = new List<MatchEventOutcome>();
        foreach (var message in new[] { first, second, third })
        {
            outcomes.Add((await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed().Outcome);
        }

        outcomes.ShouldBe([MatchEventOutcome.Processed, MatchEventOutcome.FetchedThisRound, MatchEventOutcome.Processed]);
        harness.Source.FetchedSeasons.ShouldBe([_season]);
    }

    [Theory]
    [InlineData("source.unavailable")]
    [InlineData("source.quotaExceeded")]
    public async Task MatchFinished_SourceFails_MarksSavesAndSendsNothing(string code)
    {
        // 取り込まなかったメッセージは、処理済みにしない（処理済みにすると、届き直したときに次のメッセージを送ってしまうため）
        var harness = await CreateHarnessAsync();
        var error = new[] { PortErrors.SourceUnavailable, PortErrors.SourceQuotaExceeded }.Single(e => e.Code == code);
        harness.Source.FetchError = error;
        var message = MatchFinished(harness);

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed();

        processing.Outcome.ShouldBe(MatchEventOutcome.NotImported);
        processing.Import.ShouldNotBeNull().NotImportedReason.ShouldBe(error);
        ShouldHaveSavedAndSentNothing(harness);

        // この回の取得の記録（準備の取り込みの記録は、前の回のもの）
        harness.FetchLog.Attempts.Where(a => a.AttemptedAt >= message.OccurredAt).ShouldHaveSingleItem().ErrorCode.ShouldBe(code);
        Match10(harness).Status.ShouldBe(MatchStatus.Scheduled);
    }

    [Fact]
    public async Task MatchFinished_RedeliveredAfterSourceFailure_WaitsForNextRound()
    {
        // 届き直しても、同じ回では取得元を呼び直さない（次のタイマーの回のメッセージで取り直す）
        var harness = await CreateHarnessAsync();
        harness.Source.FetchError = PortErrors.SourceUnavailable;
        var message = MatchFinished(harness);
        (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed();
        harness.Source.FetchError = null;

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed();

        processing.Outcome.ShouldBe(MatchEventOutcome.FetchedThisRound);
        harness.Source.FetchedSeasons.Count.ShouldBe(1);
        ShouldHaveSavedAndSentNothing(harness);
    }

    [Fact]
    public async Task MatchFinished_ImportedButNotFinishedInSource_StillMarksAndSends()
    {
        // 取り込んだが、その試合は取得元ではまだ試合中。ほかの試合の結果も入るので、処理済みにして次へ進める（次の回で、また確かめる）
        var harness = await CreateHarnessAsync();
        harness.Source.Matches[2] = SourceData.WithStatus(10, Harness.Kickoff, SourceData.Verdy, SourceData.Opponent, ExternalMatchStatus.InProgress);

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(MatchFinished(harness), Ct)).ShouldSucceed();

        (processing.Outcome, processing.RequestedMatchFinished).ShouldBe((MatchEventOutcome.Processed, false));
        harness.Database.SaveCount.ShouldBe(1);
        harness.Publisher.Published.Select(p => p.Message.MessageId).ShouldBe([_resultImportedId]);
    }

    [Fact]
    public async Task MatchFinished_MatchNotFound_FailsWithoutCallingSource()
    {
        var harness = await CreateHarnessAsync();
        var message = MatchFinished(harness) with { MatchId = new MatchId(999) };

        (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldFailWith(ApplicationErrors.MatchNotFound);

        harness.Calls.ShouldBeEmpty();
        ShouldHaveSavedAndSentNothing(harness);
    }

    [Fact]
    public async Task MatchFinished_SaveFails_SendsNothingAndRedeliveryDoesNotCallSourceAgain()
    {
        // 保存に失敗したら、送らず、処理済みにもならない。届き直したら、同じ回では取得元を呼ばない（次の回で取り直す）
        var harness = await CreateHarnessAsync();
        harness.Database.SaveException = new InvalidOperationException("保存できない（テスト）");
        var message = MatchFinished(harness);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.ProcessMatchEvent().ExecuteAsync(message, Ct));

        harness.Publisher.Published.ShouldBeEmpty();
        harness.ProcessedMessages.Saved.ShouldBeEmpty();

        // 届き直したときは、本番では DB が保存の前の状態に戻っているので、準備し直した状態に、すぐに保存される取得の記録だけを持ち越す
        var redelivered = await CreateHarnessAsync();
        redelivered.FetchLog.Attempts.AddRange(harness.FetchLog.Attempts.Where(a => a.AttemptedAt >= message.OccurredAt));

        var processing = (await redelivered.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed();

        processing.Outcome.ShouldBe(MatchEventOutcome.FetchedThisRound);
        redelivered.Source.FetchedSeasons.ShouldBeEmpty();
        ShouldHaveSavedAndSentNothing(redelivered);
    }

    [Fact]
    public async Task MatchFinished_SendFails_RedeliveryResendsSameIdWithoutSavingOrFetching()
    {
        // 保存してから送るまでの間に失敗した。届き直したら、処理済みなので、次のメッセージだけを同じ ID で送り直す
        var harness = await CreateHarnessAsync();
        harness.Publisher.PublishException = new InvalidOperationException("送れない（テスト）");
        var message = MatchFinished(harness);
        await Should.ThrowAsync<InvalidOperationException>(() => harness.ProcessMatchEvent().ExecuteAsync(message, Ct));
        harness.Publisher.PublishException = null;

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed();

        processing.Outcome.ShouldBe(MatchEventOutcome.AlreadyProcessed);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Source.FetchedSeasons.Count.ShouldBe(1);
        harness.Publisher.Published.Select(p => (p.Message.MessageId, p.Message.Type)).ShouldBe([(_resultImportedId, MatchEventType.ResultImported)]);
    }

    // ===== 処理済みのメッセージ =====

    [Theory]
    [InlineData(MatchEventType.MatchFinished)]
    [InlineData(MatchEventType.ResultImported)]
    public async Task AlreadyProcessed_ResendsNextWithSameIdWithoutWork(MatchEventType type)
    {
        var harness = await CreateHarnessAsync();
        var (message, expectedNext, nextType) = type == MatchEventType.MatchFinished
            ? (MatchFinished(harness), _resultImportedId, MatchEventType.ResultImported)
            : (ResultImported(harness), _ratingsRecalculatedId, MatchEventType.RatingsRecalculated);
        harness.ProcessedMessages.Saved.Add(message.MessageId);
        var replacedBefore = harness.TeamRatings.ReplaceCount;
        var forecastsBefore = harness.Forecasts.Items.Count;

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed();

        // 計算し直していない（ResultImported の予想の段階を動かすと、次の試合（12月12日）の予想が足される）
        processing.Outcome.ShouldBe(MatchEventOutcome.AlreadyProcessed);
        harness.Calls.ShouldBeEmpty();
        harness.TeamRatings.ReplaceCount.ShouldBe(replacedBefore);
        harness.Forecasts.Items.Count.ShouldBe(forecastsBefore);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.Database.SaveCount.ShouldBe(0);
        var expected = new MatchEventMessage(expectedNext, nextType, Match10(harness).Id, harness.Clock.GetUtcNow());
        harness.Publisher.Published.ShouldBe([(expected, 0)]);
    }

    [Fact]
    public async Task AlreadyProcessed_RatingsRecalculated_SendsNothing()
    {
        // 12月5日の試合は終わっているので、答え合わせの段階を動かすと、その試合の結果が置き換わる
        var harness = await CreateHarnessAsync();
        Match10(harness).RecordResult(Score.Create(2, 1).ShouldSucceed()).ShouldSucceed();
        var message = RatingsRecalculated(harness);
        harness.ProcessedMessages.Saved.Add(message.MessageId);
        var replacedBefore = harness.Evaluations.ReplaceCount;

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed();

        (processing.Outcome, processing.Sent).ShouldBe((MatchEventOutcome.AlreadyProcessed, null));
        harness.Evaluations.ReplaceCount.ShouldBe(replacedBefore);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.Database.SaveCount.ShouldBe(0);
        harness.Publisher.Published.ShouldBeEmpty();
    }

    // ===== ResultImported =====

    [Fact]
    public async Task ResultImported_RecalculatesAndSendsRatingsRecalculatedAfterOneSave()
    {
        // 12月5日の試合の結果を取り込んだあと。レーティングが変わり、次の試合（12月12日）の予想ができる
        var harness = await CreateHarnessAsync();
        Match10(harness).RecordResult(Score.Create(2, 1).ShouldSucceed()).ShouldSucceed();

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(ResultImported(harness), Ct)).ShouldSucceed();

        processing.Outcome.ShouldBe(MatchEventOutcome.Processed);
        processing.Ratings.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        processing.Forecast.ShouldBe(new ForecastStageSummary(StageOutcome.Changed, SkipReason: null));
        harness.Forecasts.Items.ShouldContain(f => f.MatchId == MatchIdOf(harness, 11));
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.ProcessedMessages.Saved.ShouldBe([_resultImportedId]);
        var expected = new MatchEventMessage(_ratingsRecalculatedId, MatchEventType.RatingsRecalculated, Match10(harness).Id, harness.Clock.GetUtcNow());
        harness.Publisher.Published.ShouldBe([(expected, 1)]);
    }

    [Fact]
    public async Task ResultImported_ForecastSkipped_ReportsReasonAndStillSends()
    {
        // 12月12日の試合のあとに処理した。次の試合がないので、予想の段階は「することがない」で、その理由も返す
        // （ログで、モデルのバージョンがないときと見分けられるように）。処理済みにして、次のメッセージを送る
        var harness = await CreateHarnessAsync();
        harness.Clock.SetUtcNow(Harness.Kickoff.AddDays(8));

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(ResultImported(harness), Ct)).ShouldSucceed();

        processing.Forecast.ShouldBe(new ForecastStageSummary(StageOutcome.Skipped, ForecastSkipReason.NoUpcomingMatch));
        harness.ProcessedMessages.Saved.ShouldBe([_resultImportedId]);
        harness.Publisher.Published.Select(p => p.Message.MessageId).ShouldBe([_ratingsRecalculatedId]);
    }

    [Fact]
    public async Task ResultImported_StageFails_SavesAndSendsNothing()
    {
        // 日程の誤り（前のシーズンの試合が、2026-27 の開幕より後にある）で、レーティングの段階が失敗する（7-3 が例外にして、ポイズンキューへ）
        var harness = await CreateHarnessAsync();
        ScheduleScenario.AddOutOfOrderPreviousSeason(harness);

        (await harness.ProcessMatchEvent().ExecuteAsync(ResultImported(harness), Ct)).ShouldFailWith(RatingErrors.OutOfOrder);

        ShouldHaveSavedAndSentNothing(harness);
    }

    [Fact]
    public async Task ResultImported_ForecastStageFails_SavesAndSendsNothing()
    {
        // 4-7 で足した新しいバージョン（v2）の係数の誤りで期待得点が上限を超え、予想の段階だけが失敗する
        // （レーティングの段階は、v2 のレーティングを作って通る）。レーティングの変更が残っていても、
        // 保存も送信もせず、処理済みにもしない（7-3 が例外にして、ポイズンキューへ）
        var harness = await CreateHarnessAsync();
        harness.ModelVersions.Items.Add(
            Make.ModelVersionOf("v2", ScheduleScenario.SeasonStart.AddDays(1), coefficients: GoalModelCoefficients.Create(2.0, 0.1, 0.12).ShouldSucceed()));

        (await harness.ProcessMatchEvent().ExecuteAsync(ResultImported(harness), Ct)).ShouldFailWith(ForecastErrors.InvalidExpectedGoals);

        ShouldHaveSavedAndSentNothing(harness);
        harness.Database.UnsavedChanges.ShouldBe(1); // レーティング（v2）の変更だけが残り、保存していない
    }

    [Fact]
    public async Task ResultImported_VerdyTeamMissing_SavesRatingsWithoutForecast()
    {
        // ヴェルディのチームがまだないときは、予想の段階を呼ばない（失敗にしない。警告のログに出す）
        var harness = await CreateHarnessAsync(registerVerdy: false, includeVerdy: false);
        Match10(harness).RecordResult(Score.Create(2, 1).ShouldSucceed()).ShouldSucceed();

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(ResultImported(harness), Ct)).ShouldSucceed();

        (processing.Outcome, processing.VerdyTeamMissing, processing.Forecast).ShouldBe((MatchEventOutcome.Processed, true, null));
        processing.Ratings.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.Publisher.Published.Select(p => p.Message.MessageId).ShouldBe([_ratingsRecalculatedId]);
    }

    // ===== RatingsRecalculated =====

    [Fact]
    public async Task RatingsRecalculated_EvaluatesAndSavesOnceWithoutSending()
    {
        var harness = await CreateHarnessAsync();
        Match10(harness).RecordResult(Score.Create(2, 1).ShouldSucceed()).ShouldSucceed();

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(RatingsRecalculated(harness), Ct)).ShouldSucceed();

        (processing.Outcome, processing.Sent).ShouldBe((MatchEventOutcome.Processed, null));
        processing.Evaluation.ShouldNotBeNull().ReplacedMatches.ShouldContain(Match10(harness).Id);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.ProcessedMessages.Saved.ShouldBe([_ratingsRecalculatedId]);
        harness.Publisher.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task RatingsRecalculated_VerdyTeamMissing_MarksWithoutEvaluating()
    {
        var harness = await CreateHarnessAsync(registerVerdy: false, includeVerdy: false);

        var processing = (await harness.ProcessMatchEvent().ExecuteAsync(RatingsRecalculated(harness), Ct)).ShouldSucceed();

        (processing.Outcome, processing.VerdyTeamMissing, processing.Evaluation).ShouldBe((MatchEventOutcome.Processed, true, null));
        harness.Evaluations.ReplaceCount.ShouldBe(0);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.ProcessedMessages.Saved.ShouldBe([_ratingsRecalculatedId]);
    }

    // ===== 試合後の処理の流れ全体（評価手順書 F8） =====

    [Fact]
    public async Task Chain_FinishedMatchIsImportedRecomputedAndEvaluated()
    {
        // 送られたメッセージを、キューの代わりに順に処理する。結果が取り込まれ、レーティングと次の試合の予想が更新され、答え合わせが記録される
        var harness = await CreateHarnessAsync();
        var messages = new List<MatchEventMessage> { MatchFinished(harness) };
        for (var i = 0; i < messages.Count; i++)
        {
            // 3つの段階で終わる（答え合わせのあとも送り続けると、このテストが終わらなくなるので、4つ目を処理する前に止める）
            i.ShouldBeLessThan(3);
            var processing = (await harness.ProcessMatchEvent().ExecuteAsync(messages[i], Ct)).ShouldSucceed();
            processing.Outcome.ShouldBe(MatchEventOutcome.Processed);
            if (processing.Sent is { } sent)
            {
                messages.Add(sent);
            }
        }

        messages.Select(m => (m.MessageId, m.Type)).ShouldBe(
        [
            (_matchFinishedId, MatchEventType.MatchFinished),
            (_resultImportedId, MatchEventType.ResultImported),
            (_ratingsRecalculatedId, MatchEventType.RatingsRecalculated),
        ]);
        Match10(harness).Status.ShouldBe(MatchStatus.Finished);
        harness.TeamRatings.Items.Values.ShouldAllBe(changes => changes.Any(c => c.MatchId == Match10(harness).Id));
        harness.Forecasts.Items.ShouldContain(f => f.MatchId == MatchIdOf(harness, 11));
        harness.Evaluations.Items.ShouldContain(e => e.MatchId == Match10(harness).Id);
        harness.Database.SaveCount.ShouldBe(3);
        harness.Database.UnsavedChanges.ShouldBe(0);

        // どのメッセージが届き直しても、計算はし直さず、次のメッセージを同じ ID で送り直すだけ
        harness.ResetSaveCount();
        foreach (var message in messages)
        {
            (await harness.ProcessMatchEvent().ExecuteAsync(message, Ct)).ShouldSucceed().Outcome.ShouldBe(MatchEventOutcome.AlreadyProcessed);
        }

        harness.Database.SaveCount.ShouldBe(0);
        harness.Publisher.Published.Skip(2).Select(p => p.Message.MessageId).ShouldBe([_resultImportedId, _ratingsRecalculatedId]);
    }

    [Fact]
    public void MessageTypes_AreTheThreeStages()
    {
        // 種類を足したら、ProcessMatchEvent の振り分けと次の段階の対応を足し、上の処理済みのテストの対応表（次の段階）にも足す
        Enum.GetValues<MatchEventType>().ShouldBe([MatchEventType.MatchFinished, MatchEventType.ResultImported, MatchEventType.RatingsRecalculated]);
    }

    // ---- 準備と確かめの補助 ----

    // registerVerdy が false なら、ヴェルディのチームを登録しない。includeVerdy が false なら、ヴェルディの代わりに新しいチーム2が出る
    private static async Task<Harness> CreateHarnessAsync(bool registerVerdy = true, bool includeVerdy = true)
    {
        var harness = new Harness(registerVerdy);
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v1", ScheduleScenario.SeasonStart));
        var verdy = includeVerdy ? SourceData.Verdy : SourceData.NewTeam(2);
        harness.Source.Matches.AddRange(
        [
            SourceData.Finished(1, ScheduleScenario.FirstResultKickoff, verdy, SourceData.OtherTeam, 2, 0),
            SourceData.Finished(2, ScheduleScenario.FirstResultKickoff.AddDays(1), SourceData.Opponent, SourceData.NewTeam(1), 1, 1),
            SourceData.Scheduled(10, Harness.Kickoff, verdy, SourceData.Opponent),
            SourceData.Scheduled(11, Harness.Kickoff.AddDays(7), SourceData.OtherTeam, verdy),
        ]);
        (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        // 取得元では、12月5日の試合が 2-1 で終わった。時計は、タイマーの回の時刻の1分後（メッセージがキューで待った時間）
        harness.Clock.SetUtcNow(_roundTime.AddMinutes(1));
        harness.Source.Matches[2] = SourceData.Finished(10, Harness.Kickoff, verdy, SourceData.Opponent, 2, 1);
        harness.Calls.Clear();
        harness.Source.FetchedSeasons.Clear();
        harness.ResetSaveCount();
        return harness;
    }

    private static MatchId MatchIdOf(Harness harness, int sourceId) =>
        harness.Matches.FindByExternalId(SourceData.MatchId(sourceId)).ShouldNotBeNull().Id;

    private static Match Match10(Harness harness) => harness.Matches.Items.Single(m => m.Id == MatchIdOf(harness, 10));

    private static MatchEventMessage MatchFinished(Harness harness) =>
        new(_matchFinishedId, MatchEventType.MatchFinished, MatchIdOf(harness, 10), _roundTime);

    private static MatchEventMessage ResultImported(Harness harness) =>
        new(_resultImportedId, MatchEventType.ResultImported, MatchIdOf(harness, 10), _roundTime);

    private static MatchEventMessage RatingsRecalculated(Harness harness) =>
        new(_ratingsRecalculatedId, MatchEventType.RatingsRecalculated, MatchIdOf(harness, 10), _roundTime);

    private static void ShouldHaveSavedAndSentNothing(Harness harness)
    {
        harness.Database.SaveCount.ShouldBe(0);
        harness.ProcessedMessages.Saved.ShouldBeEmpty();
        harness.Publisher.Published.ShouldBeEmpty();
    }

    private static void ShouldHaveDoneNothing(Harness harness)
    {
        // 何も読んでいない（処理済みかの確かめが、最初に読むもの）
        harness.ProcessedMessages.IsProcessedCalls.ShouldBe(0);
        harness.Calls.ShouldBeEmpty();
        ShouldHaveSavedAndSentNothing(harness);
    }
}
