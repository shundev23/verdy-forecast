using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Tests.Fakes;

/// <summary>
/// 足したときに決まる ID（本番では Infrastructure が決める。3-1 のポートの約束）を、テストで入れる。
/// ID の setter は private なので、リフレクションで入れる。
/// </summary>
internal static class EntityIds
{
    public static Match WithId(this Match match, int id) => Set(match, nameof(Match.Id), new MatchId(id));

    public static Team WithId(this Team team, int id) => Set(team, nameof(Team.Id), new TeamId(id));

    public static Player WithId(this Player player, int id) => Set(player, nameof(Player.Id), new PlayerId(id));

    public static Tag WithId(this Tag tag, int id) => Set(tag, nameof(Tag.Id), new TagId(id));

    private static T Set<T>(T entity, string propertyName, object id)
    {
        typeof(T).GetProperty(propertyName)!.SetValue(entity, id);
        return entity;
    }
}
