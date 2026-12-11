using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.MatchResults;

/// <summary>取り込まなかった試合や、取り込み済みの値との食い違い（ログに出す。取得元の公開データだけで、個人のデータは入らない）。</summary>
/// <param name="MatchExternalId">取得元での試合の ID。</param>
/// <param name="Error">理由（Domain の <see cref="ImportErrors"/>、<see cref="ApplicationErrors"/> の Import で始まるもの、値を作るときのエラー）。</param>
public sealed record ImportIssue(ExternalId MatchExternalId, DomainError Error);

/// <summary>シーズンを取り込んだ結果。</summary>
/// <param name="Outcome">
/// 何をしたか。取得元から取れなかったときと、受け取ったデータの形式がおかしかったときは Skipped
/// （失敗にはしない。取得を試した記録は残っている。原本は、受け取れたときだけ残っている）。
/// </param>
/// <param name="NotImportedReason">Skipped のときの理由（<see cref="PortErrors"/>）。ほかは null。</param>
/// <param name="AddedTeams">足したチームの数。</param>
/// <param name="RenamedTeams">名前を取得元に合わせて変えたチームの数。</param>
/// <param name="AddedMatches">足した試合の数。</param>
/// <param name="ChangedMatches">日時、状態、結果を変えた試合の数。</param>
/// <param name="ParserRejectedItems">
/// 形式がおかしくて、形式の確認（<see cref="IMatchResultSource.ParseAsync"/>）で外した項目の説明（形式の確認まで進んでいれば、取り込まなかったときも入る）。
/// </param>
/// <param name="RejectedItems">形式は正しいが、取り込まなかった試合。</param>
/// <param name="Discrepancies">取り込み済みの値と食い違って、変えなかったもの（自分で確かめて、必要なら手で直す）。</param>
public sealed record SeasonImport(
    StageOutcome Outcome,
    DomainError? NotImportedReason,
    int AddedTeams,
    int RenamedTeams,
    int AddedMatches,
    int ChangedMatches,
    IReadOnlyList<string> ParserRejectedItems,
    IReadOnlyList<ImportIssue> RejectedItems,
    IReadOnlyList<ImportIssue> Discrepancies);

/// <summary>
/// 試合結果の取り込み（作業指示書 3-2c）。指定したシーズンの全試合を取得元から受け取り、チームと試合を足したり変えたりする。
/// 順番は「受け取る → 原本を保存する → 形式を確かめる → 取り込む」（作業指示書 3-2「3-1 のポートを使うときに守ること」）。
/// 取得を試したら、成否にかかわらず、途中の例外や取り消しで止まっても記録する（<see cref="IFetchLog"/>。原本と記録は、すぐに保存される）。
/// 取得元から取れないときと、形式がおかしいときは、失敗にせず「取り込まなかった」（Skipped）で返し、前回までのデータで動き続ける（脅威モデルの T18）。
/// 取り込み済みの試合があるシーズンで、そのシーズンの、設定の取得元の試合が1つも届かないとき（キックオフがシーズンの期間の外の試合は数えない）も、形式がおかしいとみなす
/// （最後に取れた日時を進めて、データが新しいと誤って知らせないように）。
/// 試合の状態に定義されていない値が入っていたら、取得元の実装の誤りなので、試合を変える前に例外にする（取得を試した記録は import.interrupted）。
/// 試合は1つずつ、変える前に値を全部確かめ、取り込めないものと、取り込み済みの値との食い違いは、変えずに結果に入れる（ログに出す）。
/// キックオフがシーズンの期間に入らない試合は、取り込まない（<see cref="Season.Contains"/>。取り込み済みの試合も変えない）。
/// 試合1つの反映の決まりは Domain の <see cref="MatchImport"/>。チームの名前は取得元に合わせる。試合とチームは消さない。
/// 取得元は1つだけ（<see cref="MatchResultSourceSettings"/>）。ほかの取得元の ID が入った試合は取り込まない。
/// </summary>
public sealed class ImportSeason(
    IMatchResultSource source,
    IRawDataStore rawData,
    IFetchLog fetchLog,
    IMatchRepository matches,
    ITeamRepository teams,
    IUnitOfWork unitOfWork,
    MatchResultSourceSettings sourceSettings,
    TimeProvider clock)
{
    /// <summary>取り込んで、変えたときだけ保存する。</summary>
    public async Task<SeasonImport> ExecuteAsync(Season season, CancellationToken cancellationToken)
    {
        var staged = await StageAsync(season, cancellationToken);
        if (staged.Outcome == StageOutcome.Changed)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return staged;
    }

    /// <summary>
    /// 取り込むが、保存はしない（試合後の処理や <see cref="SyncSeason"/> で、ほかの段階と1回で保存するため）。
    /// 取得を試した記録は、すぐに保存される。原本は、受け取れたときだけ、すぐに保存される。
    /// </summary>
    public async Task<SeasonImport> StageAsync(Season season, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(season);

        // 取得を試した日時（受け取る前に読む）
        var attemptedAt = clock.GetUtcNow();
        var fetched = await FetchAsync(season, attemptedAt, cancellationToken);
        if (fetched.NotImportedReason is not null)
        {
            // 形式の確認で外した項目の説明は、取り込まなかったときも返す（ログで原因を追えるように）
            return new SeasonImport(StageOutcome.Skipped, fetched.NotImportedReason, 0, 0, 0, 0, fetched.Parsed?.RejectedItems ?? [], [], []);
        }

        // 取り込みの判定（終わった試合のキックオフが今より前か、キックオフを過ぎた試合の守り（脅威モデルの T33））に使う日時。
        // 受け取ったあとに読み直す（取得にかかった時間（タイムアウトとリトライ）の分、キックオフを過ぎたのに、過ぎる前とみなさないように）。
        // 1回の取り込みの中では、同じ日時を使う
        var now = clock.GetUtcNow();
        var parsed = fetched.Parsed!;
        var tally = new ImportTally();
        foreach (var item in parsed.Matches)
        {
            await ImportMatchAsync(season, item, now, tally, cancellationToken);
        }

        return tally.ToResult(parsed.RejectedItems);
    }

    // 受け取る → 原本を保存する → 形式を確かめる。取得を試した記録は、成否にかかわらず、例外や取り消しで止まっても残す
    private async Task<FetchResult> FetchAsync(Season season, DateTimeOffset attemptedAt, CancellationToken cancellationToken)
    {
        // 途中の例外で止まったときに記録する Code。最後まで進めば、成否に合わせて書き換える
        string? errorCode = ApplicationErrors.ImportInterrupted.Code;
        try
        {
            var fetched = await source.FetchSeasonAsync(season, cancellationToken);
            if (fetched.IsFailure)
            {
                errorCode = fetched.Error.Code;
                return new FetchResult(Parsed: null, fetched.Error);
            }

            await rawData.SaveAsync(fetched.Value, cancellationToken);
            if (fetched.Value.Source != sourceSettings.Name)
            {
                throw new InvalidOperationException("受け取った原本の取得元が、設定の取得元と違います（設定の誤り）。");
            }

            var parsed = await source.ParseAsync(fetched.Value, cancellationToken);
            if (parsed.IsFailure)
            {
                errorCode = parsed.Error.Code;
                return new FetchResult(Parsed: null, parsed.Error);
            }

            // 定義されていない状態は、取得元の実装の誤り。試合を1つも変えないうちに止める
            if (parsed.Value.Matches.Any(m => !Enum.IsDefined(m.Status)))
            {
                throw new InvalidOperationException("取得元の試合の状態に、定義されていない値が入っています（取得元の実装の誤り）。");
            }

            if (!parsed.Value.Matches.Any(m => IsForSeason(m, season)) && (await matches.ListAsync(cancellationToken)).Any(m => m.Season == season))
            {
                errorCode = PortErrors.SourceInvalidResponse.Code;
                return new FetchResult(parsed.Value, PortErrors.SourceInvalidResponse);
            }

            errorCode = null;
            return new FetchResult(parsed.Value, NotImportedReason: null);
        }
        finally
        {
            // 止められたとき（キャンセル）も、取得元を呼んだかもしれないので記録する
            await fetchLog.RecordAsync(new FetchAttempt(sourceSettings.Name, attemptedAt, errorCode), CancellationToken.None);
        }
    }

    // 取り込むシーズンの、設定の取得元の試合か（取り込み済みのシーズンで、これが1つも届かないときは、形式がおかしいとみなす）
    // 取り込むシーズンの、設定の取得元の試合か。キックオフがシーズンの期間の外の試合は数えない（どれも期間の外なら、試合が届かないのと同じく、
    // 形式がおかしいとみなす。前のシーズンの日程が届いたときなどに、最後に取れた日時を進めないように）
    private bool IsForSeason(ExternalMatch item, Season season) =>
        IsFromConfiguredSource(item)
        && Season.Create(item.Season) is { IsSuccess: true } itemSeason
        && itemSeason.Value == season
        && (item.Kickoff is not { } kickoff || season.Contains(KickoffTime.From(kickoff)));

    private bool IsFromConfiguredSource(ExternalMatch item) =>
        item.Id.Source == sourceSettings.Name && item.Home.Id.Source == sourceSettings.Name && item.Away.Id.Source == sourceSettings.Name;

    private async Task ImportMatchAsync(Season season, ExternalMatch item, DateTimeOffset now, ImportTally tally, CancellationToken cancellationToken)
    {
        var state = Validate(item, season, now);
        if (state.IsFailure)
        {
            tally.Rejected.Add(new ImportIssue(item.Id, state.Error));
            return;
        }

        var home = await teams.FindByExternalIdAsync(item.Home.Id, cancellationToken);
        var away = await teams.FindByExternalIdAsync(item.Away.Id, cancellationToken);
        var match = await matches.FindByExternalIdAsync(item.Id, cancellationToken);
        if (match is not null)
        {
            // 取り込み済みの試合のチームは、どちらも取り込み済み。取得元のチームが見つからなければ、別の試合になっている
            var applied = home is null || away is null
                ? new MatchImportResult(Changed: false, ImportErrors.DifferentMatch)
                : MatchImport.Apply(match, season, home.Id, away.Id, state.Value, now);
            if (applied.Changed)
            {
                tally.ChangedMatches.Add(match.Id);
            }

            if (applied.Discrepancy is not null)
            {
                tally.Discrepancies.Add(new ImportIssue(item.Id, applied.Discrepancy));
            }

            // 別の試合になっていたら、チームの名前も変えない（項目そのものが疑わしいため）
            if (applied.Discrepancy != ImportErrors.DifferentMatch)
            {
                RenameToSource(home!, item.Home, item, tally);
                RenameToSource(away!, item.Away, item, tally);
            }

            return;
        }

        await AddMatchAsync(season, item, state.Value, home, away, tally, cancellationToken);
    }

    // 取り込んでいない試合を足す。足すチームの名前も、チームを足す前に確かめる
    private async Task AddMatchAsync(
        Season season,
        ExternalMatch item,
        SourceMatchState state,
        Team? home,
        Team? away,
        ImportTally tally,
        CancellationToken cancellationToken)
    {
        if (state.Kickoff is null)
        {
            tally.Rejected.Add(new ImportIssue(item.Id, ImportErrors.KickoffUndecided));
            return;
        }

        if (item.Home.Id == item.Away.Id)
        {
            tally.Rejected.Add(new ImportIssue(item.Id, MatchErrors.SameTeams));
            return;
        }

        var homeName = home is null ? Name.Create(item.Home.Name) : null;
        var awayName = away is null ? Name.Create(item.Away.Name) : null;
        var invalidName = homeName is { IsFailure: true } ? homeName : awayName is { IsFailure: true } ? awayName : null;
        if (invalidName is not null)
        {
            tally.Rejected.Add(new ImportIssue(item.Id, invalidName.Error!));
            return;
        }

        // 前からあるチームは、名前を取得元に合わせる（足すチームは、取得元の名前で作る）
        if (home is not null)
        {
            RenameToSource(home, item.Home, item, tally);
        }

        if (away is not null)
        {
            RenameToSource(away, item.Away, item, tally);
        }

        home ??= await AddTeamAsync(homeName!.Value, item.Home.Id, tally, cancellationToken);
        away ??= await AddTeamAsync(awayName!.Value, item.Away.Id, tally, cancellationToken);

        // 日時とチームは上で確かめているので、失敗しない
        var created = MatchImport.Create(season, home.Id, away.Id, state);
        if (created.IsFailure)
        {
            throw new InvalidOperationException("取り込む試合を作れませんでした（確かめ方の誤り）。エラー: " + created.Error.Code);
        }

        await matches.AddAsync(created.Value, item.Id, cancellationToken);
        tally.AddedMatches++;
    }

    private async Task<Team> AddTeamAsync(Name name, ExternalId externalId, ImportTally tally, CancellationToken cancellationToken)
    {
        var team = Team.Create(name);
        await teams.AddAsync(team, externalId, cancellationToken);
        tally.AddedTeams++;
        return team;
    }

    // 変える前に、試合1つの値を全部確かめる（足すチームの名前は、足すときに確かめる）
    private Result<SourceMatchState> Validate(ExternalMatch item, Season season, DateTimeOffset now)
    {
        if (item.Status == ExternalMatchStatus.Other)
        {
            return Result.Failure<SourceMatchState>(ApplicationErrors.ImportUnsupportedStatus);
        }

        if (!IsFromConfiguredSource(item))
        {
            return Result.Failure<SourceMatchState>(ApplicationErrors.ImportOtherSource);
        }

        var itemSeason = Season.Create(item.Season);
        if (itemSeason.IsFailure)
        {
            return Result.Failure<SourceMatchState>(itemSeason.Error);
        }

        if (itemSeason.Value != season)
        {
            return Result.Failure<SourceMatchState>(ApplicationErrors.ImportOtherSeason);
        }

        // シーズンの期間に入らないキックオフは、日程の日時の誤りとみなす（取り込み済みの試合も変えない。脅威モデルの T15）
        var kickoff = item.Kickoff is { } value ? KickoffTime.From(value) : null;
        if (kickoff is not null && !season.Contains(kickoff))
        {
            return Result.Failure<SourceMatchState>(ImportErrors.KickoffOutsideSeason);
        }

        // 得点は、終わった試合のものだけ使う（試合中や中断のときの途中のスコアは使わない）
        Score? score = null;
        if (item.Status == ExternalMatchStatus.Finished && item.HomeGoals is { } homeGoals && item.AwayGoals is { } awayGoals)
        {
            var created = Score.Create(homeGoals, awayGoals);
            if (created.IsFailure)
            {
                return Result.Failure<SourceMatchState>(created.Error);
            }

            score = created.Value;
        }

        return SourceMatchState.Create(ToSourceStatus(item.Status), kickoff, score, now);
    }

    // チームの名前を取得元に合わせる。取得元の名前が使えないときは、変えずに食い違いとして残す
    private static void RenameToSource(Team team, ExternalTeam sourceTeam, ExternalMatch item, ImportTally tally)
    {
        var name = Name.Create(sourceTeam.Name);
        if (name.IsFailure)
        {
            tally.Discrepancies.Add(new ImportIssue(item.Id, name.Error));
            return;
        }

        if (name.Value != team.Name)
        {
            team.Rename(name.Value);
            tally.RenamedTeams.Add(team.Id);
        }
    }

    // 取得元の状態を、Domain の取得元の状態に直す（その他と、定義されていない値は、ここに来る前に外している）
    private static SourceMatchStatus ToSourceStatus(ExternalMatchStatus status) => status switch
    {
        ExternalMatchStatus.Scheduled => SourceMatchStatus.Scheduled,
        ExternalMatchStatus.InProgress => SourceMatchStatus.InProgress,
        ExternalMatchStatus.Postponed => SourceMatchStatus.Postponed,
        ExternalMatchStatus.Suspended => SourceMatchStatus.Suspended,
        ExternalMatchStatus.Finished => SourceMatchStatus.Finished,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "取り込める状態ではありません。"),
    };

    // 受け取って形式を確かめた結果。取り込まないときは理由が入る（形式の確認まで進んでいれば、その結果も入る）
    private sealed record FetchResult(ParsedMatchResults? Parsed, DomainError? NotImportedReason);

    // 1回の取り込みで数えるもの
    private sealed class ImportTally
    {
        public int AddedTeams { get; set; }

        public int AddedMatches { get; set; }

        // 同じチームや試合が何度出てきても、1つと数える
        public HashSet<TeamId> RenamedTeams { get; } = [];

        public HashSet<MatchId> ChangedMatches { get; } = [];

        public List<ImportIssue> Rejected { get; } = [];

        public List<ImportIssue> Discrepancies { get; } = [];

        public SeasonImport ToResult(IReadOnlyList<string> parserRejectedItems)
        {
            var changed = AddedTeams + RenamedTeams.Count + AddedMatches + ChangedMatches.Count > 0;
            return new SeasonImport(
                changed ? StageOutcome.Changed : StageOutcome.Unchanged,
                NotImportedReason: null,
                AddedTeams,
                RenamedTeams.Count,
                AddedMatches,
                ChangedMatches.Count,
                parserRejectedItems,
                Rejected,
                Discrepancies);
        }
    }
}
