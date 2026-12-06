using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VerdyForecast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MatchReviews",
                columns: table => new
                {
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    Memo = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchReviews", x => x.MatchId);
                    table.ForeignKey(
                        name: "FK_MatchReviews_Matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "Matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MatchStats",
                columns: table => new
                {
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    OpponentCornerKicks = table.Column<int>(type: "int", nullable: true),
                    OpponentDistanceKm = table.Column<decimal>(type: "decimal(6,3)", precision: 6, scale: 3, nullable: true),
                    OpponentPossessionPercent = table.Column<int>(type: "int", nullable: true),
                    OpponentShots = table.Column<int>(type: "int", nullable: true),
                    OpponentShotsOnTarget = table.Column<int>(type: "int", nullable: true),
                    OpponentSprints = table.Column<int>(type: "int", nullable: true),
                    VerdyCornerKicks = table.Column<int>(type: "int", nullable: true),
                    VerdyDistanceKm = table.Column<decimal>(type: "decimal(6,3)", precision: 6, scale: 3, nullable: true),
                    VerdyPossessionPercent = table.Column<int>(type: "int", nullable: true),
                    VerdyShots = table.Column<int>(type: "int", nullable: true),
                    VerdyShotsOnTarget = table.Column<int>(type: "int", nullable: true),
                    VerdySprints = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchStats", x => x.MatchId);
                    table.ForeignKey(
                        name: "FK_MatchStats_MatchReviews_MatchId",
                        column: x => x.MatchId,
                        principalTable: "MatchReviews",
                        principalColumn: "MatchId");
                });

            migrationBuilder.CreateTable(
                name: "PlayerAppearances",
                columns: table => new
                {
                    PlayerId = table.Column<int>(type: "int", nullable: false),
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    Minutes = table.Column<int>(type: "int", nullable: false),
                    Goals = table.Column<int>(type: "int", nullable: false),
                    Assists = table.Column<int>(type: "int", nullable: false),
                    YellowCards = table.Column<int>(type: "int", nullable: false),
                    SentOff = table.Column<bool>(type: "bit", nullable: false),
                    OwnGoals = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerAppearances", x => new { x.MatchId, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_PlayerAppearances_MatchReviews_MatchId",
                        column: x => x.MatchId,
                        principalTable: "MatchReviews",
                        principalColumn: "MatchId");
                    table.ForeignKey(
                        name: "FK_PlayerAppearances_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReviewTags",
                columns: table => new
                {
                    TagId = table.Column<int>(type: "int", nullable: false),
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReviewTags", x => new { x.MatchId, x.TagId });
                    table.CheckConstraint("CK_ReviewTags_Source", "[Source] IN (N'Suggested', N'Manual')");
                    table.ForeignKey(
                        name: "FK_ReviewTags_MatchReviews_MatchId",
                        column: x => x.MatchId,
                        principalTable: "MatchReviews",
                        principalColumn: "MatchId");
                    table.ForeignKey(
                        name: "FK_ReviewTags_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MatchMvps",
                columns: table => new
                {
                    PlayerId = table.Column<int>(type: "int", nullable: false),
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    IsManual = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchMvps", x => new { x.MatchId, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_MatchMvps_MatchReviews_MatchId",
                        column: x => x.MatchId,
                        principalTable: "MatchReviews",
                        principalColumn: "MatchId");
                    table.ForeignKey(
                        name: "FK_MatchMvps_PlayerAppearances_MatchId_PlayerId",
                        columns: x => new { x.MatchId, x.PlayerId },
                        principalTable: "PlayerAppearances",
                        principalColumns: new[] { "MatchId", "PlayerId" });
                });

            migrationBuilder.CreateTable(
                name: "PlayerRatings",
                columns: table => new
                {
                    PlayerId = table.Column<int>(type: "int", nullable: false),
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    Reference = table.Column<decimal>(type: "decimal(3,1)", precision: 3, scale: 1, nullable: true),
                    Final = table.Column<decimal>(type: "decimal(3,1)", precision: 3, scale: 1, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerRatings", x => new { x.MatchId, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_PlayerRatings_MatchReviews_MatchId",
                        column: x => x.MatchId,
                        principalTable: "MatchReviews",
                        principalColumn: "MatchId");
                    table.ForeignKey(
                        name: "FK_PlayerRatings_PlayerAppearances_MatchId_PlayerId",
                        columns: x => new { x.MatchId, x.PlayerId },
                        principalTable: "PlayerAppearances",
                        principalColumns: new[] { "MatchId", "PlayerId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_MatchMvps_MatchId",
                table: "MatchMvps",
                column: "MatchId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlayerAppearances_PlayerId",
                table: "PlayerAppearances",
                column: "PlayerId");

            migrationBuilder.CreateIndex(
                name: "IX_ReviewTags_TagId",
                table: "ReviewTags",
                column: "TagId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MatchMvps");

            migrationBuilder.DropTable(
                name: "MatchStats");

            migrationBuilder.DropTable(
                name: "PlayerRatings");

            migrationBuilder.DropTable(
                name: "ReviewTags");

            migrationBuilder.DropTable(
                name: "PlayerAppearances");

            migrationBuilder.DropTable(
                name: "MatchReviews");
        }
    }
}
