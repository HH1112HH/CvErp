using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CvErp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEInvoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Invoices_SalesOrderId",
                table: "Invoices");

            migrationBuilder.AddColumn<DateTime>(
                name: "AcceptedAt",
                table: "Invoices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AdjustmentDirection",
                table: "Invoices",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EInvoiceStatus",
                table: "Invoices",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "Invoices",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                table: "Invoices",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttemptAt",
                table: "Invoices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderName",
                table: "Invoices",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RelatedInvoiceId",
                table: "Invoices",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SendAttempts",
                table: "Invoices",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "SentAt",
                table: "Invoices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SignedAt",
                table: "Invoices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxAuthorityCode",
                table: "Invoices",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TransactionId",
                table: "Invoices",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_EInvoiceStatus_NextAttemptAt",
                table: "Invoices",
                columns: new[] { "EInvoiceStatus", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_RelatedInvoiceId_Replacement",
                table: "Invoices",
                column: "RelatedInvoiceId",
                unique: true,
                filter: "[RelatedInvoiceId] IS NOT NULL AND [Kind] = 2 AND [EInvoiceStatus] <> 4");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_SalesOrderId",
                table: "Invoices",
                column: "SalesOrderId",
                unique: true,
                filter: "[SalesOrderId] IS NOT NULL AND [Status] = 1 AND [Kind] = 0 AND [EInvoiceStatus] <> 4");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_TransactionId",
                table: "Invoices",
                column: "TransactionId",
                unique: true,
                filter: "[TransactionId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Invoices_AdjustmentDirection",
                table: "Invoices",
                sql: "([Kind] = 1 AND [AdjustmentDirection] IS NOT NULL) OR ([Kind] <> 1 AND [AdjustmentDirection] IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_Invoices_RelatedInvoiceId",
                table: "Invoices",
                column: "RelatedInvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_Invoices_RelatedInvoiceId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_EInvoiceStatus_NextAttemptAt",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_RelatedInvoiceId_Replacement",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_SalesOrderId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_TransactionId",
                table: "Invoices");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Invoices_AdjustmentDirection",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "AcceptedAt",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "AdjustmentDirection",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "EInvoiceStatus",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "LastError",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "ProviderName",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "RelatedInvoiceId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "SendAttempts",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "SentAt",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "SignedAt",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "TaxAuthorityCode",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "TransactionId",
                table: "Invoices");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_SalesOrderId",
                table: "Invoices",
                column: "SalesOrderId",
                unique: true,
                filter: "[SalesOrderId] IS NOT NULL AND [Status] = 1");
        }
    }
}
