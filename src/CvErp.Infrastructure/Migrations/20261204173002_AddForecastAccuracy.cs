using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CvErp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddForecastAccuracy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "IntervalCoverage",
                table: "ForecastRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Mase",
                table: "ForecastRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "NaiveRollingWapeMean",
                table: "ForecastRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "NaiveWape",
                table: "ForecastRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RollingOrigins",
                table: "ForecastRuns",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RollingWapeMax",
                table: "ForecastRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RollingWapeMean",
                table: "ForecastRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RollingWapeMin",
                table: "ForecastRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Wape",
                table: "ForecastRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ForecastAccuracies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ForecastRunId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    Model = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    HoldoutMonths = table.Column<int>(type: "int", nullable: false),
                    Mae = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Mape = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Rmse = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Wape = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Mase = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    NaiveMape = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    NaiveWape = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    NaiveMase = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    IntervalCoverage = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    RollingOrigins = table.Column<int>(type: "int", nullable: false),
                    RollingWapeMean = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    RollingWapeMin = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    RollingWapeMax = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    NaiveRollingWapeMean = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    LjungBoxPValue = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForecastAccuracies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ForecastAccuracies_ForecastRuns_ForecastRunId",
                        column: x => x.ForecastRunId,
                        principalTable: "ForecastRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ForecastAccuracies_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ForecastAccuracies_ForecastRunId_ItemId",
                table: "ForecastAccuracies",
                columns: new[] { "ForecastRunId", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ForecastAccuracies_ItemId",
                table: "ForecastAccuracies",
                column: "ItemId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ForecastAccuracies");

            migrationBuilder.DropColumn(
                name: "IntervalCoverage",
                table: "ForecastRuns");

            migrationBuilder.DropColumn(
                name: "Mase",
                table: "ForecastRuns");

            migrationBuilder.DropColumn(
                name: "NaiveRollingWapeMean",
                table: "ForecastRuns");

            migrationBuilder.DropColumn(
                name: "NaiveWape",
                table: "ForecastRuns");

            migrationBuilder.DropColumn(
                name: "RollingOrigins",
                table: "ForecastRuns");

            migrationBuilder.DropColumn(
                name: "RollingWapeMax",
                table: "ForecastRuns");

            migrationBuilder.DropColumn(
                name: "RollingWapeMean",
                table: "ForecastRuns");

            migrationBuilder.DropColumn(
                name: "RollingWapeMin",
                table: "ForecastRuns");

            migrationBuilder.DropColumn(
                name: "Wape",
                table: "ForecastRuns");
        }
    }
}
