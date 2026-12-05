using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Masters;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Masters;

/// <summary>
/// マスタのユースケース（RegisterPlayer、ChangePlayer、CreateTag、ChangeTag。画面 S6）を、本物の DB で動かす。1回の実行を1つのスコープで動かし、
/// 別のスコープで読み戻す。マスタは自分の記録ではないので、監査ログに入れない（3-2e。脅威モデルの T14）。
/// </summary>
public class MasterUseCaseTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RegisterAndChangePlayer_AreSavedWithoutAuditLogs()
    {
        var auditRowsBefore = await CountAuditRowsAsync();
        var shirtNumber = database.NextShirtNumber();
        var newShirtNumber = database.NextShirtNumber();

        var id = (await RunAsync(services => new RegisterPlayer(Players(services), UnitOfWork(services))
            .ExecuteAsync(new RegisterPlayerCommand("登録した選手", shirtNumber.Value, Position.Forward, IsActive: true), Ct))).Value;
        (await RunAsync(services => new ChangePlayer(Players(services), UnitOfWork(services))
            .ExecuteAsync(new ChangePlayerCommand(id, "変えた選手", newShirtNumber.Value, Position.Midfielder, IsActive: false), Ct))).Value
            .ShouldBe(SaveKind.Changed);

        await using var scope = database.CreateScope();
        var player = (await Players(scope.ServiceProvider).FindAsync(id, Ct)).ShouldNotBeNull();
        (player.Name, player.ShirtNumber, player.Position, player.IsActive)
            .ShouldBe((TestData.NameOf("変えた選手"), newShirtNumber, Position.Midfielder, false));
        (await CountAuditRowsAsync()).ShouldBe(auditRowsBefore);
    }

    [Fact]
    public async Task CreateAndChangeTag_SaveOrderOnlyAndCaseOnlyKeywordChanges_WithoutAuditLogs()
    {
        // キーワードは、順番だけ、大文字と小文字だけの直しも、変更として保存する（ChangeTag は1文字も違わないときだけ「今と同じ」）
        var auditRowsBefore = await CountAuditRowsAsync();
        var name = TestData.NewTagName().Value;
        var id = (await RunAsync(services => new CreateTag(Tags(services), UnitOfWork(services))
            .ExecuteAsync(new CreateTagCommand(name, TagKind.Good, ["Press", "カウンター"]), Ct))).Value;
        (await KeywordsAsync(id)).ShouldBe(["Press", "カウンター"]);

        (await ChangeTagAsync(id, name, ["カウンター", "Press"])).ShouldBe(SaveKind.Changed);
        (await KeywordsAsync(id)).ShouldBe(["カウンター", "Press"]);

        (await ChangeTagAsync(id, name, ["カウンター", "PRESS"])).ShouldBe(SaveKind.Changed);
        (await KeywordsAsync(id)).ShouldBe(["カウンター", "PRESS"]);

        (await ChangeTagAsync(id, name, ["カウンター", "PRESS"])).ShouldBe(SaveKind.Unchanged);
        (await CountAuditRowsAsync()).ShouldBe(auditRowsBefore);
    }

    private static IPlayerRepository Players(IServiceProvider services) => services.GetRequiredService<IPlayerRepository>();

    private static ITagRepository Tags(IServiceProvider services) => services.GetRequiredService<ITagRepository>();

    private static IUnitOfWork UnitOfWork(IServiceProvider services) => services.GetRequiredService<IUnitOfWork>();

    // 1回の実行を、1つのスコープで動かす（本番の入口と同じ）
    private async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> execute)
    {
        await using var scope = database.CreateScope();
        return await execute(scope.ServiceProvider);
    }

    private async Task<SaveKind> ChangeTagAsync(TagId id, string name, IReadOnlyList<string> keywords) =>
        (await RunAsync(services => new ChangeTag(Tags(services), UnitOfWork(services))
            .ExecuteAsync(new ChangeTagCommand(id, name, keywords, IsActive: true), Ct))).Value;

    private async Task<IReadOnlyList<string>> KeywordsAsync(TagId id)
    {
        await using var scope = database.CreateScope();
        return (await Tags(scope.ServiceProvider).FindAsync(id, Ct)).ShouldNotBeNull().Keywords.Values;
    }

    private async Task<int> CountAuditRowsAsync()
    {
        await using var scope = database.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().AuditLogs.CountAsync(Ct);
    }
}
