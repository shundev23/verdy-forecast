using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VerdyForecast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddForecastsRatingsEvaluations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "ForecastIds",
                incrementBy: 10);

            migrationBuilder.CreateTable(
                name: "ModelVersions",
                columns: table => new
                {
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EloK = table.Column<double>(type: "float", nullable: false),
                    EloHomeAdvantage = table.Column<double>(type: "float", nullable: false),
                    EloCarryOver = table.Column<double>(type: "float", nullable: false),
                    HomeIntercept = table.Column<double>(type: "float", nullable: false),
                    AwayIntercept = table.Column<double>(type: "float", nullable: false),
                    Slope = table.Column<double>(type: "float", nullable: false),
                    CoefficientsDataCutoff = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    BeatsBaselines = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModelVersions", x => x.Name);
                    table.CheckConstraint("CK_ModelVersions_CoefficientsDataCutoff", "DATEPART(TZOFFSET, [CoefficientsDataCutoff]) = 0");
                    table.CheckConstraint("CK_ModelVersions_EloCarryOver", "[EloCarryOver] >= 0 AND [EloCarryOver] <= 1");
                    table.CheckConstraint("CK_ModelVersions_EloHomeAdvantage", "[EloHomeAdvantage] >= 0 AND [EloHomeAdvantage] <= 400");
                    table.CheckConstraint("CK_ModelVersions_EloK", "[EloK] > 0 AND [EloK] <= 100");
                    table.CheckConstraint("CK_ModelVersions_Name", "DATALENGTH([Name]) > 0 AND [Name] NOT LIKE N'%[^-0-9A-Za-z._]%'");
                });

            // 手で書き足したもの: ModelVersions の行を変えず、消さないトリガー（作業指示書の「4-1c で決めたこと」の⑤）。
            // 変える行がない UPDATE と DELETE は通す。CREATE TRIGGER はバッチの最初の文でないと流せないので、やり直せる形のスクリプト
            // （migrations script --idempotent。IF の中に入る）でも流せるように、EXEC で流す。表を消すとトリガーも消えるので、Down では消さない
            migrationBuilder.Sql(
                "EXEC(N'CREATE TRIGGER [TR_ModelVersions_NoUpdateOrDelete] ON [ModelVersions] AFTER UPDATE, DELETE AS "
                + "BEGIN SET NOCOUNT ON; IF EXISTS (SELECT 1 FROM deleted) "
                + "THROW 50000, N''ModelVersions の行は変えず、消さない（値を変えるときは、新しい名前で登録する）。'', 1; END')");

            migrationBuilder.CreateTable(
                name: "ProcessedMessages",
                columns: table => new
                {
                    MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessedMessages", x => x.MessageId);
                });

            migrationBuilder.CreateTable(
                name: "Evaluations",
                columns: table => new
                {
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Rps = table.Column<double>(type: "float", nullable: false),
                    Brier = table.Column<double>(type: "float", nullable: false),
                    LogLoss = table.Column<double>(type: "float", nullable: false),
                    Hit = table.Column<bool>(type: "bit", nullable: false),
                    ExactScore = table.Column<bool>(type: "bit", nullable: true),
                    GoalDifference = table.Column<bool>(type: "bit", nullable: true),
                    ModelVersionName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ForecastCreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: true),
                    ForecastDataAsOf = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Evaluations", x => new { x.MatchId, x.Subject });
                    table.CheckConstraint("CK_Evaluations_Forecast", "([ModelVersionName] IS NULL AND [ForecastCreatedAt] IS NULL AND [ForecastDataAsOf] IS NULL) OR ([ModelVersionName] IS NOT NULL AND [ForecastCreatedAt] IS NOT NULL AND [ForecastDataAsOf] IS NOT NULL)");
                    table.CheckConstraint("CK_Evaluations_Score", "([ExactScore] IS NULL AND [GoalDifference] IS NULL) OR ([ExactScore] IS NOT NULL AND [GoalDifference] IS NOT NULL)");
                    table.CheckConstraint("CK_Evaluations_Subject", "[Subject] IN (N'Model', N'MyPredictionBeforeReveal', N'MyPredictionFinal', N'UniformBaseline', N'LeagueFrequencyBaseline')");
                    table.ForeignKey(
                        name: "FK_Evaluations_Matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "Matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Evaluations_ModelVersions_ModelVersionName",
                        column: x => x.ModelVersionName,
                        principalTable: "ModelVersions",
                        principalColumn: "Name",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Forecasts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    ModelVersionName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    DataAsOf = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    HomeRatingBefore = table.Column<double>(type: "float", nullable: false),
                    AwayRatingBefore = table.Column<double>(type: "float", nullable: false),
                    HomeExpectedGoals = table.Column<double>(type: "float", nullable: false),
                    AwayExpectedGoals = table.Column<double>(type: "float", nullable: false),
                    HomeWinProbability = table.Column<double>(type: "float", nullable: false),
                    DrawProbability = table.Column<double>(type: "float", nullable: false),
                    AwayWinProbability = table.Column<double>(type: "float", nullable: false),
                    ScoreDistribution = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EloStartSeason = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Forecasts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Forecasts_Matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "Matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Forecasts_ModelVersions_ModelVersionName",
                        column: x => x.ModelVersionName,
                        principalTable: "ModelVersions",
                        principalColumn: "Name",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeamRatings",
                columns: table => new
                {
                    ModelVersionName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    Kickoff = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    HomeTeamId = table.Column<int>(type: "int", nullable: false),
                    HomeBefore = table.Column<double>(type: "float", nullable: false),
                    HomeAfter = table.Column<double>(type: "float", nullable: false),
                    AwayTeamId = table.Column<int>(type: "int", nullable: false),
                    AwayBefore = table.Column<double>(type: "float", nullable: false),
                    AwayAfter = table.Column<double>(type: "float", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamRatings", x => new { x.ModelVersionName, x.MatchId });
                    table.ForeignKey(
                        name: "FK_TeamRatings_Matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "Matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeamRatings_ModelVersions_ModelVersionName",
                        column: x => x.ModelVersionName,
                        principalTable: "ModelVersions",
                        principalColumn: "Name",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeamRatings_Teams_AwayTeamId",
                        column: x => x.AwayTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeamRatings_Teams_HomeTeamId",
                        column: x => x.HomeTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Evaluations_ModelVersionName",
                table: "Evaluations",
                column: "ModelVersionName");

            migrationBuilder.CreateIndex(
                name: "IX_Forecasts_MatchId_CreatedAt",
                table: "Forecasts",
                columns: new[] { "MatchId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Forecasts_ModelVersionName",
                table: "Forecasts",
                column: "ModelVersionName");

            migrationBuilder.CreateIndex(
                name: "IX_TeamRatings_AwayTeamId",
                table: "TeamRatings",
                column: "AwayTeamId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamRatings_HomeTeamId",
                table: "TeamRatings",
                column: "HomeTeamId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamRatings_MatchId",
                table: "TeamRatings",
                column: "MatchId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Evaluations");

            migrationBuilder.DropTable(
                name: "Forecasts");

            migrationBuilder.DropTable(
                name: "ProcessedMessages");

            migrationBuilder.DropTable(
                name: "TeamRatings");

            migrationBuilder.DropTable(
                name: "ModelVersions");

            migrationBuilder.DropSequence(
                name: "ForecastIds");
        }
    }
}
