using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Players;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>選手のリポジトリが、3-1 のポートの約束を、本物の SQL Server で守るか。</summary>
public class PlayerRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AddAsync_DecidesIdBeforeSave_AndSearchesReturnTheUnsavedPlayer()
    {
        await using var scope = database.CreateScope();
        var players = Players(scope);
        var player = Player.Register(TestData.NameOf("選手1"), database.NextShirtNumber(), Position.Forward);

        await players.AddAsync(player, Ct);

        player.Id.ShouldNotBe(default);
        (await players.FindAsync(player.Id, Ct)).ShouldBeSameAs(player);
        (await players.ListAsync(Ct)).Count(p => ReferenceEquals(p, player)).ShouldBe(1);
    }

    [Fact]
    public async Task AddAsync_PlayerWithId_Throws()
    {
        // 足すのは新しい選手だけ（ID の決まった選手を足すと、別の選手の行を上書きしかねない。フェイクは断らないが、ポートの約束は同じ）
        var id = await SavePlayerAsync("選手1", database.NextShirtNumber(), Position.Defender, isActive: true);
        await using var scope = database.CreateScope();
        var players = Players(scope);
        var saved = (await players.FindAsync(id, Ct)).ShouldNotBeNull();

        var exception = await Should.ThrowAsync<ArgumentException>(() => players.AddAsync(saved, Ct));

        exception.ParamName.ShouldBe("player");
    }

    [Theory]
    [InlineData(Position.Goalkeeper, true)]
    [InlineData(Position.Defender, false)]
    [InlineData(Position.Midfielder, true)]
    [InlineData(Position.Forward, false)]
    public async Task Saved_IsFoundFromAnotherScopeWithTheSameValues(Position position, bool isActive)
    {
        // 名前は50文字（列の最大）
        var name = TestData.NameOf(new string('名', 49) + "前");
        var shirtNumber = database.NextShirtNumber();
        var id = await SavePlayerAsync(name.Value, shirtNumber, position, isActive);

        await using var scope = database.CreateScope();
        var players = Players(scope);
        var found = (await players.FindAsync(id, Ct)).ShouldNotBeNull();

        (found.Name, found.ShirtNumber, found.Position, found.IsActive).ShouldBe((name, shirtNumber, position, isActive));
        (await players.ListAsync(Ct)).Count(p => p.Id == id).ShouldBe(1);
    }

    [Fact]
    public async Task LoadedPlayerChanged_IsSavedBySaveChanges()
    {
        var id = await SavePlayerAsync("前の名前", database.NextShirtNumber(), Position.Midfielder, isActive: true);
        var newNumber = database.NextShirtNumber();
        await using (var scope = database.CreateScope())
        {
            var player = (await Players(scope).FindAsync(id, Ct)).ShouldNotBeNull();
            player.Update(TestData.NameOf("新しい名前"), newNumber, Position.Goalkeeper);
            player.Deactivate();
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        var found = (await Players(other).FindAsync(id, Ct)).ShouldNotBeNull();
        (found.Name, found.ShirtNumber, found.Position, found.IsActive)
            .ShouldBe((TestData.NameOf("新しい名前"), newNumber, Position.Goalkeeper, false));
    }

    [Fact]
    public async Task InactivePlayers_MayShareTheShirtNumberOfAnActivePlayer()
    {
        // 背番号の一意は、在籍中の選手どうしだけ（作業指示書 3-2e の 4-1 への申し送り）
        var shirtNumber = database.NextShirtNumber();
        var active = await SavePlayerAsync("在籍中の選手", shirtNumber, Position.Forward, isActive: true);
        var firstInactive = await SavePlayerAsync("前にいた選手1", shirtNumber, Position.Forward, isActive: false);
        var secondInactive = await SavePlayerAsync("前にいた選手2", shirtNumber, Position.Forward, isActive: false);

        await using var scope = database.CreateScope();
        var players = await Players(scope).ListAsync(Ct);
        players.Where(p => p.ShirtNumber == shirtNumber).Select(p => p.Id).ShouldBe([active, firstInactive, secondInactive], ignoreOrder: true);
    }

    private static IPlayerRepository Players(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IPlayerRepository>();

    private async Task<PlayerId> SavePlayerAsync(string name, ShirtNumber shirtNumber, Position position, bool isActive)
    {
        await using var scope = database.CreateScope();
        var player = Player.Register(TestData.NameOf(name), shirtNumber, position);
        if (!isActive)
        {
            player.Deactivate();
        }

        await Players(scope).AddAsync(player, Ct);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        return player.Id;
    }
}
