using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;

namespace VerdyForecast.Application.Tests.Fakes;

/// <summary>戦術タグの候補を出すサービスのフェイク。返す語句か失敗を決めておき、受け取ったメモを残す。</summary>
internal sealed class FakeTagSuggester : ITagSuggester
{
    public Result<IReadOnlyList<string>> Response { get; set; } = Result.Success<IReadOnlyList<string>>([]);

    public List<string> ReceivedMemos { get; } = [];

    public Task<Result<IReadOnlyList<string>>> SuggestAsync(string memo, CancellationToken cancellationToken)
    {
        ReceivedMemos.Add(memo);
        return Task.FromResult(Response);
    }
}
