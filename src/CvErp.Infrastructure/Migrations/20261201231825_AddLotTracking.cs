using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CvErp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddLotTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LotId",
                table: "StockDocumentLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LotId",
                table: "ProductionOutputs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LotId",
                table: "MaterialIssueLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsLotTracked",
                table: "Items",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LotId",
                table: "InventoryTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ItemLots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    LotNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ManufacturingDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReceivedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SupplierId = table.Column<int>(type: "int", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemLots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ItemLots_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ItemLots_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockDocumentLines_LotId",
                table: "StockDocumentLines",
                column: "LotId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOutputs_LotId",
                table: "ProductionOutputs",
                column: "LotId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialIssueLines_LotId",
                table: "MaterialIssueLines",
                column: "LotId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryTransactions_LotId_WarehouseId",
                table: "InventoryTransactions",
                columns: new[] { "LotId", "WarehouseId" });

            migrationBuilder.CreateIndex(
                name: "IX_ItemLots_ItemId_ExpiryDate",
                table: "ItemLots",
                columns: new[] { "ItemId", "ExpiryDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ItemLots_ItemId_LotNumber",
                table: "ItemLots",
                columns: new[] { "ItemId", "LotNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItemLots_SupplierId",
                table: "ItemLots",
                column: "SupplierId");

            migrationBuilder.AddForeignKey(
                name: "FK_InventoryTransactions_ItemLots_LotId",
                table: "InventoryTransactions",
                column: "LotId",
                principalTable: "ItemLots",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MaterialIssueLines_ItemLots_LotId",
                table: "MaterialIssueLines",
                column: "LotId",
                principalTable: "ItemLots",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionOutputs_ItemLots_LotId",
                table: "ProductionOutputs",
                column: "LotId",
                principalTable: "ItemLots",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockDocumentLines_ItemLots_LotId",
                table: "StockDocumentLines",
                column: "LotId",
                principalTable: "ItemLots",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InventoryTransactions_ItemLots_LotId",
                table: "InventoryTransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_MaterialIssueLines_ItemLots_LotId",
                table: "MaterialIssueLines");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionOutputs_ItemLots_LotId",
                table: "ProductionOutputs");

            migrationBuilder.DropForeignKey(
                name: "FK_StockDocumentLines_ItemLots_LotId",
                table: "StockDocumentLines");

            migrationBuilder.DropTable(
                name: "ItemLots");

            migrationBuilder.DropIndex(
                name: "IX_StockDocumentLines_LotId",
                table: "StockDocumentLines");

            migrationBuilder.DropIndex(
                name: "IX_ProductionOutputs_LotId",
                table: "ProductionOutputs");

            migrationBuilder.DropIndex(
                name: "IX_MaterialIssueLines_LotId",
                table: "MaterialIssueLines");

            migrationBuilder.DropIndex(
                name: "IX_InventoryTransactions_LotId_WarehouseId",
                table: "InventoryTransactions");

            migrationBuilder.DropColumn(
                name: "LotId",
                table: "StockDocumentLines");

            migrationBuilder.DropColumn(
                name: "LotId",
                table: "ProductionOutputs");

            migrationBuilder.DropColumn(
                name: "LotId",
                table: "MaterialIssueLines");

            migrationBuilder.DropColumn(
                name: "IsLotTracked",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "LotId",
                table: "InventoryTransactions");
        }
    }
}
