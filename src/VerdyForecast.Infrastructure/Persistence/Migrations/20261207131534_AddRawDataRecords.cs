using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VerdyForecast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRawDataRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RawDataRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Source = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Location = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Sha256 = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Length = table.Column<long>(type: "bigint", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    FetchedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RawDataRecords", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RawDataRecords_Location",
                table: "RawDataRecords",
                column: "Location",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RawDataRecords_Source_FetchedAt",
                table: "RawDataRecords",
                columns: new[] { "Source", "FetchedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RawDataRecords");
        }
    }
}
