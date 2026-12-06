using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VerdyForecast.Domain.Players;

namespace VerdyForecast.Infrastructure.Persistence.Configurations;

/// <summary>Players（Domain の Player をそのまま保存する）。選手は消さない（在籍中でなくする）。</summary>
internal sealed class PlayerConfiguration : IEntityTypeConfiguration<Player>
{
    /// <summary>ポジションの列の長さ。</summary>
    public const int PositionMaxLength = 20;

    public void Configure(EntityTypeBuilder<Player> builder)
    {
        builder.ToTable("Players", table => table.HasCheckConstraint("CK_Players_Position", CheckConstraints.DefinedNames<Position>("Position")));

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).UseHiLo(Sequences.PlayerIds);
        builder.Property(p => p.Name).IsRequired();
        builder.Property(p => p.ShirtNumber).IsRequired();
        builder.Property(p => p.Position).HasConversion<string>().HasMaxLength(PositionMaxLength).UseCollation(SqlServerSetup.BinaryCollation);
        builder.Property(p => p.IsActive);

        // 在籍中の選手どうしで、背番号が重ならない（在籍中でない選手とは重なってよい。作業指示書 3-2e の 4-1 への申し送り）。
        // アプリでも確かめている（RosterRule）ので、違反は同時に保存したときにだけ起きる。そのときは player.shirtNumberTaken の 409 にする
        builder.HasIndex(p => p.ShirtNumber)
            .IsUnique()
            .HasFilter("[IsActive] = 1")
            .HasDatabaseName(ConflictConstraints.PlayersActiveShirtNumber);
    }
}
