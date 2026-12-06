using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VerdyForecast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlayersTagsMyPredictionsAndAuditLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "PlayerIds",
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "TagIds",
                startValue: 17L,
                incrementBy: 10);

            migrationBuilder.CreateTable(
                name: "AuditLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    Target = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_BIN2"),
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogs", x => x.Id);
                    table.CheckConstraint("CK_AuditLogs_Action", "[Action] IN (N'Created', N'Changed', N'Deleted')");
                    table.CheckConstraint("CK_AuditLogs_Target", "[Target] IN (N'MyPrediction', N'MatchReview')");
                    table.ForeignKey(
                        name: "FK_AuditLogs_Matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "Matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MyPredictions",
                columns: table => new
                {
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    Choice = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EvaluationSource = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EnteredAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    ModelRevealedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    EvaluationDraw = table.Column<int>(type: "int", nullable: false),
                    EvaluationLoss = table.Column<int>(type: "int", nullable: false),
                    EvaluationWin = table.Column<int>(type: "int", nullable: false),
                    PercentDraw = table.Column<int>(type: "int", nullable: true),
                    PercentLoss = table.Column<int>(type: "int", nullable: true),
                    PercentWin = table.Column<int>(type: "int", nullable: true),
                    PredictedGoalsAgainst = table.Column<int>(type: "int", nullable: false),
                    PredictedGoalsFor = table.Column<int>(type: "int", nullable: false),
                    SnapshotChoice = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true, collation: "Latin1_General_100_BIN2"),
                    SnapshotEvaluationSource = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true, collation: "Latin1_General_100_BIN2"),
                    SnapshotUpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: true),
                    SnapshotEvaluationDraw = table.Column<int>(type: "int", nullable: true),
                    SnapshotEvaluationLoss = table.Column<int>(type: "int", nullable: true),
                    SnapshotEvaluationWin = table.Column<int>(type: "int", nullable: true),
                    SnapshotPercentDraw = table.Column<int>(type: "int", nullable: true),
                    SnapshotPercentLoss = table.Column<int>(type: "int", nullable: true),
                    SnapshotPercentWin = table.Column<int>(type: "int", nullable: true),
                    SnapshotPredictedGoalsAgainst = table.Column<int>(type: "int", nullable: true),
                    SnapshotPredictedGoalsFor = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyPredictions", x => x.MatchId);
                    table.CheckConstraint("CK_MyPredictions_Choice", "[Choice] IN (N'Win', N'Draw', N'Loss')");
                    table.CheckConstraint("CK_MyPredictions_EvaluationSource", "[EvaluationSource] IN (N'Entered', N'ConvertedByRuleV1')");
                    table.CheckConstraint("CK_MyPredictions_Percentages", "([PercentWin] IS NULL AND [PercentDraw] IS NULL AND [PercentLoss] IS NULL) OR ([PercentWin] IS NOT NULL AND [PercentDraw] IS NOT NULL AND [PercentLoss] IS NOT NULL)");
                    table.CheckConstraint("CK_MyPredictions_Snapshot", "([ModelRevealedAt] IS NULL AND [SnapshotChoice] IS NULL AND [SnapshotPredictedGoalsFor] IS NULL AND [SnapshotPredictedGoalsAgainst] IS NULL AND [SnapshotEvaluationWin] IS NULL AND [SnapshotEvaluationDraw] IS NULL AND [SnapshotEvaluationLoss] IS NULL AND [SnapshotEvaluationSource] IS NULL AND [SnapshotUpdatedAt] IS NULL AND [SnapshotPercentWin] IS NULL AND [SnapshotPercentDraw] IS NULL AND [SnapshotPercentLoss] IS NULL) OR ([ModelRevealedAt] IS NOT NULL AND [SnapshotChoice] IS NOT NULL AND [SnapshotPredictedGoalsFor] IS NOT NULL AND [SnapshotPredictedGoalsAgainst] IS NOT NULL AND [SnapshotEvaluationWin] IS NOT NULL AND [SnapshotEvaluationDraw] IS NOT NULL AND [SnapshotEvaluationLoss] IS NOT NULL AND [SnapshotEvaluationSource] IS NOT NULL AND [SnapshotUpdatedAt] IS NOT NULL)");
                    table.CheckConstraint("CK_MyPredictions_SnapshotChoice", "[SnapshotChoice] IN (N'Win', N'Draw', N'Loss')");
                    table.CheckConstraint("CK_MyPredictions_SnapshotEvaluationSource", "[SnapshotEvaluationSource] IN (N'Entered', N'ConvertedByRuleV1')");
                    table.CheckConstraint("CK_MyPredictions_SnapshotPercentages", "([SnapshotPercentWin] IS NULL AND [SnapshotPercentDraw] IS NULL AND [SnapshotPercentLoss] IS NULL) OR ([SnapshotPercentWin] IS NOT NULL AND [SnapshotPercentDraw] IS NOT NULL AND [SnapshotPercentLoss] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_MyPredictions_Matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "Matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Players",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ShirtNumber = table.Column<int>(type: "int", nullable: false),
                    Position = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Players", x => x.Id);
                    table.CheckConstraint("CK_Players_Position", "[Position] IN (N'Goalkeeper', N'Defender', N'Midfielder', N'Forward')");
                });

            migrationBuilder.CreateTable(
                name: "Tags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Kind = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Keywords = table.Column<string>(type: "nvarchar(209)", maxLength: 209, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tags", x => x.Id);
                    table.CheckConstraint("CK_Tags_Kind", "[Kind] IN (N'Good', N'Bad')");
                });

            migrationBuilder.CreateTable(
                name: "AuditLogItems",
                columns: table => new
                {
                    AuditLogId = table.Column<long>(type: "bigint", nullable: false),
                    Item = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogItems", x => new { x.AuditLogId, x.Item });
                    table.CheckConstraint("CK_AuditLogItems_Item", "[Item] IN (N'Choice', N'PredictedScore', N'Percentages', N'Appearances', N'Ratings', N'Mvp', N'Tags', N'Memo', N'Stats')");
                    table.ForeignKey(
                        name: "FK_AuditLogItems_AuditLogs_AuditLogId",
                        column: x => x.AuditLogId,
                        principalTable: "AuditLogs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_MatchId",
                table: "AuditLogs",
                column: "MatchId");

            migrationBuilder.CreateIndex(
                name: "IX_Players_ShirtNumber",
                table: "Players",
                column: "ShirtNumber",
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Tags_Kind_Name",
                table: "Tags",
                columns: new[] { "Kind", "Name" },
                unique: true);

            // 手で足したもの: D9 の最初のリスト（作業指示書 D9 の表の順に、ID 1〜16。キーワードは改行で区切る）。HasData は使わない
            // （あとでモデルを変えたときに、画面 S6 で直したキーワードを上書きすることがあるため）。タグの採番は 17 から始まる
            // （TagIds の startValue。Sequences.InitialTagCount）。このマイグレーションを当てるときに1回だけ入る
            migrationBuilder.InsertData(
                table: "Tags",
                columns: new[] { "Id", "Kind", "Name", "Keywords", "IsActive" },
                columnTypes: new[] { "int", "nvarchar(10)", "nvarchar(50)", "nvarchar(209)", "bit" },
                values: new object[,]
                {
                    { 1, "Good", "前線からのプレス", "プレス\nハイプレス\n前から\n前線から", true },
                    { 2, "Good", "ショートカウンター", "カウンター\nショートカウンター\n高い位置で奪", true },
                    { 3, "Good", "ビルドアップ", "ビルドアップ\n組み立て\n後ろから", true },
                    { 4, "Good", "サイド攻撃", "サイド\nクロス\nワイド\nサイド攻撃", true },
                    { 5, "Good", "セットプレー", "セットプレー\nコーナー\nCK\nフリーキック\nFK", true },
                    { 6, "Good", "守備の連動", "守備\nブロック\n連動\n堅守", true },
                    { 7, "Good", "攻守の切り替え", "切り替え\nトランジション", true },
                    { 8, "Good", "決定力", "決定力\n決め切", true },
                    { 9, "Bad", "プレスがはまらない", "プレス\nはまらない\n剥がされ", true },
                    { 10, "Bad", "ビルドアップのミス", "ビルドアップ\nパスミス\n奪われ\nミス", true },
                    { 11, "Bad", "中盤の間延び", "間延び\n中盤\nスペース", true },
                    { 12, "Bad", "背後を取られる", "背後\n裏\nライン", true },
                    { 13, "Bad", "セットプレーの失点", "セットプレー\nコーナー\nCK\n失点", true },
                    { 14, "Bad", "決定力不足", "決定力\n外し\n決め切れ", true },
                    { 15, "Bad", "交代策", "交代\n采配", true },
                    { 16, "Bad", "終盤の失速", "終盤\n失速\n運動量\n足が止ま", true },
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditLogItems");

            migrationBuilder.DropTable(
                name: "MyPredictions");

            migrationBuilder.DropTable(
                name: "Players");

            migrationBuilder.DropTable(
                name: "Tags");

            migrationBuilder.DropTable(
                name: "AuditLogs");

            migrationBuilder.DropSequence(
                name: "PlayerIds");

            migrationBuilder.DropSequence(
                name: "TagIds");
        }
    }
}
