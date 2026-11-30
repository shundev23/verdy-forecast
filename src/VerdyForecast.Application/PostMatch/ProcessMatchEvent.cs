using System.Diagnostics;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Evaluation;
using VerdyForecast.Application.Forecasts;
using VerdyForecast.Application.MatchResults;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Ratings;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.PostMatch;

/// <summary>
/// 試合後の処理のメッセージを、どう終えたか（7-3 がログの重さを決める）。どの結果でも、取り込みの結果（Import）の取り込まなかった試合と
/// 食い違いは、作業指示書 3-2c の 7-3 への申し送りのとおり、警告のログに出す。
/// </summary>
public enum MatchEventOutcome
{
    /// <summary>処理して、処理済みの記録と一緒に1回で保存し、次のメッセージを送った（答え合わせのあとは送らない）。情報のログ</summary>
    Processed,

    /// <summary>処理済みだったので、処理はせず、保存もせずに、次のメッセージだけを同じ ID で送り直した。情報のログ</summary>
    AlreadyProcessed,

    /// <summary>
    /// MatchFinished で、取得元から取れなかった（つながらない、回数の上限、形式がおかしい。理由は Import.NotImportedReason）。
    /// 処理済みにも保存もせず、次のタイマーの回のメッセージで取り直す。警告のログ（9-2 の「外部 API の連続した失敗」のアラートに数える）
    /// </summary>
    NotImported,

    /// <summary>
    /// MatchFinished で、同じタイマーの回に、もう取得元を呼んでいた（メッセージの日時以後に試した記録がある）。取得元を呼ばず、
    /// 処理済みにも保存もせず、次のタイマーの回のメッセージで取り直す。取得を試した記録が残ったあとで失敗したメッセージのリトライも、これで終わる。
    /// 情報のログ（失敗した取得は、取得した側が警告にしている。取得のあとの失敗は、例外のログに残っている）
    /// </summary>
    FetchedThisRound,
}

/// <summary>予想の段階の結果（ログに出す。予想の中身は入れない。脅威モデルの T11）。</summary>
/// <param name="Outcome">何をしたか。</param>
/// <param name="SkipReason">Skipped のときの理由。ほかは null。</param>
public sealed record ForecastStageSummary(StageOutcome Outcome, ForecastSkipReason? SkipReason);

/// <summary>
/// 試合後の処理のメッセージを処理した結果（7-3 がログに出す。個人のデータと、モデルの予想の中身は入れない。脅威モデルの T11、T23）。
/// 呼ばなかった段階と、その段階にない値は null。
/// </summary>
/// <param name="Outcome">どう終えたか。</param>
/// <param name="Sent">送った次のメッセージ。送らなかったら null。</param>
public sealed record MatchEventProcessing(MatchEventOutcome Outcome, MatchEventMessage? Sent)
{
    /// <summary>MatchFinished の取り込みの結果（取り込まなかったときも入る）。</summary>
    public SeasonImport? Import { get; init; }

    /// <summary>
    /// MatchFinished で、頼まれた試合が終わっているか（取り込み済みで終わっていたときは true、取り込んだときは取り込みのあとの状態）。
    /// FetchedThisRound と NotImported では null。
    /// </summary>
    public bool? RequestedMatchFinished { get; init; }

    /// <summary>FetchedThisRound のとき、その回に試した記録。</summary>
    public FetchAttempt? RoundAttempt { get; init; }

    /// <summary>ResultImported のレーティングの段階の結果。</summary>
    public RatingsRecalculation? Ratings { get; init; }

    /// <summary>ResultImported の予想の段階の結果。</summary>
    public ForecastStageSummary? Forecast { get; init; }

    /// <summary>RatingsRecalculated の答え合わせの段階の結果。</summary>
    public EvaluationUpdate? Evaluation { get; init; }

    /// <summary>ヴェルディのチームがまだないので、予想や答え合わせの段階を呼ばなかった（設定の誤りかもしれないので、警告のログに出す）。</summary>
    public bool VerdyTeamMissing { get; init; }
}

/// <summary>
/// 試合後の処理のメッセージを1つ処理する（作業指示書 3-2c-2。キューの処理（7-3）は、どのメッセージでも、これを呼ぶ）。
/// <list type="bullet">
/// <item>処理済みのメッセージなら、処理はせず、保存もせずに、次のメッセージだけを同じ ID で送り直す（保存してから送るまでの間に失敗したときのため）。</item>
/// <item>MatchFinished: 取り込み済みで終わった試合なら、取得元を呼ばない。同じタイマーの回に、もう取得元を呼んでいたら（メッセージの日時以後に試した記録があれば）、
/// 何もせずに次の回に任せる（1日の回数を守るため。取得を試した記録が残ったあとで失敗したメッセージのリトライも、ここで止まり、次の回で取り直す。
/// 取得の記録も書けなかったとき（DB に書けないとき）は、リトライのたびに取得元を呼び、ポイズンキューに入る）。
/// 取り込んだら、その試合がまだ終わっていなくても、処理済みにして ResultImported を送る（ほかの試合の結果も入るため）。
/// 取得元から取れなかったら、処理済みにも保存もしない。</item>
/// <item>ResultImported: レーティングと予想の段階。RatingsRecalculated: 答え合わせの段階。
/// どちらも、ヴェルディのチームがまだないときは、予想と答え合わせの段階を呼ばない（作業指示書「3-2b-2 の方針で決めたこと」の 3-2c への申し送り。3-2b-3 で足した）。</item>
/// <item>処理したら、処理済みの記録と段階の変更を1回で保存してから、次のメッセージを送る（保存に失敗したら送らない）。
/// 段階が失敗したら（日程の誤りなど）、何も保存も送りもせずに失敗を返す（7-3 が例外にして、リトライのあとポイズンキューに入る。T22）。</item>
/// </list>
/// </summary>
public sealed class ProcessMatchEvent(
    IProcessedMessageStore processedMessages,
    IEventPublisher publisher,
    IMatchRepository matches,
    ITeamRepository teams,
    IFetchLog fetchLog,
    ImportSeason importSeason,
    RecalculateRatings recalculateRatings,
    UpdateForecast updateForecast,
    EvaluateMatches evaluateMatches,
    IUnitOfWork unitOfWork,
    MatchResultSourceSettings sourceSettings,
    VerdyTeamSettings verdyTeam,
    TimeProvider clock)
{
    public async Task<Result<MatchEventProcessing>> ExecuteAsync(MatchEventMessage message, CancellationToken cancellationToken)
    {
        // プログラムの誤り（7-2 や 7-3 の誤り）。何かを読んだり変えたりする前に止める
        ArgumentNullException.ThrowIfNull(message);
        if (!Enum.IsDefined(message.Type))
        {
            throw new ArgumentOutOfRangeException(nameof(message), message.Type, "定義されていないメッセージの種類です。");
        }

        if (message.MessageId == Guid.Empty || message.OccurredAt == default)
        {
            throw new ArgumentException("メッセージの ID か日時が入っていません。", nameof(message));
        }

        if (await processedMessages.IsProcessedAsync(message.MessageId, cancellationToken))
        {
            var resent = await PublishNextAsync(message, cancellationToken);
            return Result.Success(new MatchEventProcessing(MatchEventOutcome.AlreadyProcessed, resent));
        }

        // 種類を足したら、ここと次の段階の対応（PublishNextAsync）も足す（足し忘れたら、上で確かめたあとなので届かない分岐で止まる）
        return message.Type switch
        {
            MatchEventType.MatchFinished => await MatchFinishedAsync(message, cancellationToken),
            MatchEventType.ResultImported => await ResultImportedAsync(message, cancellationToken),
            MatchEventType.RatingsRecalculated => await RatingsRecalculatedAsync(message, cancellationToken),
            _ => throw new UnreachableException("試合後の処理の種類の振り分けがありません: " + message.Type),
        };
    }

    private async Task<Result<MatchEventProcessing>> MatchFinishedAsync(MatchEventMessage message, CancellationToken cancellationToken)
    {
        var match = await matches.FindAsync(message.MatchId, cancellationToken);
        if (match is null)
        {
            return Result.Failure<MatchEventProcessing>(ApplicationErrors.MatchNotFound);
        }

        // 取り込み済みで終わった試合なら、取得元を呼ばない（1日の回数を節約する。作業指示書 3-2「3-1 のポートを使うときに守ること」）
        if (match.Status == MatchStatus.Finished)
        {
            return Result.Success(await CompleteAsync(
                message,
                new MatchEventProcessing(MatchEventOutcome.Processed, Sent: null) { RequestedMatchFinished = true },
                cancellationToken));
        }

        // 同じタイマーの回のメッセージで、取得元を1回だけ呼ぶ（失敗した取得も、その回の取得に数える）
        var lastAttempt = await fetchLog.FindLastAttemptAsync(sourceSettings.Name, cancellationToken);
        if (lastAttempt is not null && lastAttempt.AttemptedAt >= message.OccurredAt)
        {
            return Result.Success(new MatchEventProcessing(MatchEventOutcome.FetchedThisRound, Sent: null) { RoundAttempt = lastAttempt });
        }

        var import = await importSeason.StageAsync(match.Season, cancellationToken);
        if (import.Outcome == StageOutcome.Skipped)
        {
            return Result.Success(new MatchEventProcessing(MatchEventOutcome.NotImported, Sent: null) { Import = import });
        }

        return Result.Success(await CompleteAsync(
            message,
            new MatchEventProcessing(MatchEventOutcome.Processed, Sent: null)
            {
                Import = import,
                RequestedMatchFinished = match.Status == MatchStatus.Finished,
            },
            cancellationToken));
    }

    private async Task<Result<MatchEventProcessing>> ResultImportedAsync(MatchEventMessage message, CancellationToken cancellationToken)
    {
        var ratings = await recalculateRatings.StageAsync(cancellationToken);
        if (ratings.IsFailure)
        {
            return Result.Failure<MatchEventProcessing>(ratings.Error);
        }

        var processing = new MatchEventProcessing(MatchEventOutcome.Processed, Sent: null) { Ratings = ratings.Value };
        if (!await VerdyTeamExistsAsync(cancellationToken))
        {
            return Result.Success(await CompleteAsync(message, processing with { VerdyTeamMissing = true }, cancellationToken));
        }

        var forecast = await updateForecast.StageAsync(cancellationToken);
        if (forecast.IsFailure)
        {
            return Result.Failure<MatchEventProcessing>(forecast.Error);
        }

        var summary = new ForecastStageSummary(forecast.Value.Outcome, forecast.Value.SkipReason);
        return Result.Success(await CompleteAsync(message, processing with { Forecast = summary }, cancellationToken));
    }

    private async Task<Result<MatchEventProcessing>> RatingsRecalculatedAsync(MatchEventMessage message, CancellationToken cancellationToken)
    {
        var processing = new MatchEventProcessing(MatchEventOutcome.Processed, Sent: null);
        if (!await VerdyTeamExistsAsync(cancellationToken))
        {
            return Result.Success(await CompleteAsync(message, processing with { VerdyTeamMissing = true }, cancellationToken));
        }

        var evaluation = await evaluateMatches.StageAsync(cancellationToken);
        if (evaluation.IsFailure)
        {
            return Result.Failure<MatchEventProcessing>(evaluation.Error);
        }

        return Result.Success(await CompleteAsync(message, processing with { Evaluation = evaluation.Value }, cancellationToken));
    }

    // 処理済みにして、段階の変更と一緒に1回で保存してから、次のメッセージを送る（保存に失敗したら、例外のまま送らない）
    private async Task<MatchEventProcessing> CompleteAsync(MatchEventMessage message, MatchEventProcessing processing, CancellationToken cancellationToken)
    {
        await processedMessages.MarkProcessedAsync(message.MessageId, clock.GetUtcNow(), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return processing with { Sent = await PublishNextAsync(message, cancellationToken) };
    }

    // 次の段階のメッセージを送る（答え合わせのあとは、次の段階がないので送らない）
    private async Task<MatchEventMessage?> PublishNextAsync(MatchEventMessage received, CancellationToken cancellationToken)
    {
        MatchEventType? nextType = received.Type switch
        {
            MatchEventType.MatchFinished => MatchEventType.ResultImported,
            MatchEventType.ResultImported => MatchEventType.RatingsRecalculated,
            MatchEventType.RatingsRecalculated => null,
            _ => throw new UnreachableException("試合後の処理の次の段階がありません: " + received.Type),
        };
        if (nextType is not { } type)
        {
            return null;
        }

        var next = new MatchEventMessage(MatchEventIds.NextId(received.MessageId, type), type, received.MatchId, clock.GetUtcNow());
        await publisher.PublishAsync(next, cancellationToken);
        return next;
    }

    // 取り込んだチームも、保存の前に見つかる（3-1 のポートの約束）
    private async Task<bool> VerdyTeamExistsAsync(CancellationToken cancellationToken) =>
        await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken) is not null;
}
