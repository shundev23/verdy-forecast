using System.Text;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Tests.Fakes;

// 試合結果の取り込みのポートのフェイク。原本と取得を試した記録は、IUnitOfWork とは別にすぐに保存される約束なので、FakeDatabase を使わない。
// 呼んだ順番を、共有の Calls に残す（「受け取る → 原本を保存する → 形式を確かめる」と、取得を試した記録を確かめるため）。
// 本物の実装（HTTP、EF Core）と同じく、取り消された CancellationToken を受け取ったら OperationCanceledException を出す

/// <summary>取得元のフェイク。受け取ったデータの中身は使わず、形式を確かめた結果として、Matches と RejectedItems を返す。</summary>
internal sealed class FakeMatchResultSource(List<string> calls, TimeProvider clock) : IMatchResultSource
{
    public const string FetchCall = "fetch";
    public const string ParseCall = "parse";

    /// <summary>原本の取得元の名前（設定と違うときのテスト用に変えられる）。</summary>
    public string DocumentSource { get; set; } = "test-source";

    /// <summary>受け取るときの失敗（null なら受け取れる）。</summary>
    public DomainError? FetchError { get; set; }

    /// <summary>受け取るときに出す例外（null なら出さない。取得元の実装の想定外の失敗）。</summary>
    public Exception? FetchException { get; set; }

    /// <summary>形式を確かめるときの失敗（null なら確かめに通る）。</summary>
    public DomainError? ParseError { get; set; }

    /// <summary>形式を確かめるときに出す例外（null なら出さない）。</summary>
    public Exception? ParseException { get; set; }

    /// <summary>受け取るあいだに動かすもの（時計を進めて、取得にかかった時間を表すなど。null なら何もしない）。</summary>
    public Action? OnFetch { get; set; }

    /// <summary>形式の確かめに通った試合。</summary>
    public List<ExternalMatch> Matches { get; } = [];

    /// <summary>形式がおかしくて外した項目の説明。</summary>
    public List<string> RejectedItems { get; } = [];

    /// <summary>取得したシーズン（呼ばれた順）。</summary>
    public List<Season> FetchedSeasons { get; } = [];

    /// <summary>形式を確かめた原本（呼ばれた順）。</summary>
    public List<RawDocument> ParsedDocuments { get; } = [];

    public Task<Result<RawDocument>> FetchSeasonAsync(Season season, CancellationToken cancellationToken)
    {
        calls.Add(FetchCall);
        FetchedSeasons.Add(season);
        cancellationToken.ThrowIfCancellationRequested();
        OnFetch?.Invoke();
        if (FetchException is not null)
        {
            throw FetchException;
        }

        if (FetchError is not null)
        {
            return Task.FromResult(Result.Failure<RawDocument>(FetchError));
        }

        var document = new RawDocument(
            DocumentSource,
            "fetch-" + FetchedSeasons.Count,
            clock.GetUtcNow(),
            "application/json",
            Encoding.UTF8.GetBytes("{\"season\":\"" + season.Value + "\"}"));
        return Task.FromResult(Result.Success(document));
    }

    public Task<Result<ParsedMatchResults>> ParseAsync(RawDocument document, CancellationToken cancellationToken)
    {
        calls.Add(ParseCall);
        ParsedDocuments.Add(document);
        cancellationToken.ThrowIfCancellationRequested();
        if (ParseException is not null)
        {
            throw ParseException;
        }

        return Task.FromResult(ParseError is not null
            ? Result.Failure<ParsedMatchResults>(ParseError)
            : Result.Success(new ParsedMatchResults([.. Matches], [.. RejectedItems])));
    }
}

/// <summary>原本の保存のフェイク。</summary>
internal sealed class FakeRawDataStore(List<string> calls) : IRawDataStore
{
    public const string SaveCall = "saveRaw";

    /// <summary>保存した原本。</summary>
    public List<RawDocument> Saved { get; } = [];

    /// <summary>保存のときに出す例外（null なら出さない）。</summary>
    public Exception? SaveException { get; set; }

    public Task<RawDataRecord> SaveAsync(RawDocument document, CancellationToken cancellationToken)
    {
        calls.Add(SaveCall);
        cancellationToken.ThrowIfCancellationRequested();
        if (SaveException is not null)
        {
            throw SaveException;
        }

        Saved.Add(document);
        var location = $"raw/{document.Source}/{document.FetchedAt:yyyy/MM/dd}/{document.FetchId}.json";
        return Task.FromResult(new RawDataRecord(document.Source, location, "0000", document.FetchedAt));
    }
}

/// <summary>取得を試した記録のフェイク。</summary>
internal sealed class FakeFetchLog(List<string> calls) : IFetchLog
{
    public const string RecordCall = "recordAttempt";

    /// <summary>記録（記録した順）。</summary>
    public List<FetchAttempt> Attempts { get; } = [];

    public Task RecordAsync(FetchAttempt attempt, CancellationToken cancellationToken)
    {
        // 取り消されたら記録しない（本物の実装と同じ。取り込みは、取り消されても記録するために、取り消さない token を渡す）
        cancellationToken.ThrowIfCancellationRequested();
        calls.Add(RecordCall);
        Attempts.Add(attempt);
        return Task.CompletedTask;
    }

    // どちらも、足した順ではなく、試した日時でいちばん新しいもの。試した日時が同じなら、あとから足したほう（ポートの約束。
    // OrderBy は同じ値の並びを保つので、最後が、あとから足したもの）
    public Task<FetchAttempt?> FindLastSuccessAsync(string source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Attempts.Where(a => a.Source == source && a.ErrorCode is null).OrderBy(a => a.AttemptedAt).LastOrDefault());
    }

    public Task<FetchAttempt?> FindLastAttemptAsync(string source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Attempts.Where(a => a.Source == source).OrderBy(a => a.AttemptedAt).LastOrDefault());
    }
}

/// <summary>
/// 取得元を呼んだ回数の記録を読むポートのフェイク（画面 S7。書き込みはないので、Calls には残さない）。
/// Days に入れた日を、日の始まりの古い順に、新しいほうから days 日分まで返す（フェイクは、今日がどの日かを持たない）。
/// </summary>
internal sealed class FakeSourceUsageReader : ISourceUsageReader
{
    /// <summary>記録のある日（取得元の名前は見ない）。</summary>
    public List<DailyUsage> Days { get; } = [];

    /// <summary>頼まれた取得元の名前と日数（呼ばれた順）。</summary>
    public List<(string Source, int Days)> Requests { get; } = [];

    public Task<IReadOnlyList<DailyUsage>> ListRecentDaysAsync(string source, int days, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add((source, days));
        return Task.FromResult<IReadOnlyList<DailyUsage>>([.. Days.OrderBy(d => d.DayStart).TakeLast(days)]);
    }
}
