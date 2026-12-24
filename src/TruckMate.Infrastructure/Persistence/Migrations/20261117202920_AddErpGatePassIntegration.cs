using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TruckMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddErpGatePassIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_ErpSyncOutbox_Transaction_Profile_Operation",
                table: "ErpSyncOutbox");

            migrationBuilder.AddColumn<string>(
                name: "ErpDocumentKind",
                table: "WeighTransactions",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ErpFlow",
                table: "WeighTransactions",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ErpOperationCode",
                table: "WeighTransactions",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ErpRecordNumber",
                table: "WeighTransactions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatePassNumber",
                table: "WeighTransactions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MaterialNameSnapshot",
                table: "WeighTransactions",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupplierNameSnapshot",
                table: "WeighTransactions",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TransferNumber",
                table: "WeighTransactions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ErpIntegrationProfileId",
                table: "ErpSyncOutbox",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<int>(
                name: "ConfigVersion",
                table: "ErpSyncOutbox",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatePassNumber",
                table: "ErpSyncOutbox",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ErpGatePassSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    BaseUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    EncryptedApiKey = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ApiKeyExpiresOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    ConfigJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    LastTestAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastTestSucceeded = table.Column<bool>(type: "bit", nullable: true),
                    LastTestMessage = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ErpGatePassSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WeighTransactions_GatePassNumber",
                table: "WeighTransactions",
                column: "GatePassNumber",
                filter: "[GatePassNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ErpSyncOutbox_GatePass_Operation",
                table: "ErpSyncOutbox",
                columns: new[] { "GatePassNumber", "OperationType" },
                filter: "[GatePassNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_ErpSyncOutbox_GatePass_Transaction_Operation",
                table: "ErpSyncOutbox",
                columns: new[] { "WeighTransactionId", "OperationType" },
                unique: true,
                filter: "[GatePassNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_ErpSyncOutbox_Transaction_Profile_Operation",
                table: "ErpSyncOutbox",
                columns: new[] { "WeighTransactionId", "ErpIntegrationProfileId", "OperationType" },
                unique: true,
                filter: "[ErpIntegrationProfileId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ErpGatePassSettings");

            migrationBuilder.DropIndex(
                name: "IX_WeighTransactions_GatePassNumber",
                table: "WeighTransactions");

            migrationBuilder.DropIndex(
                name: "IX_ErpSyncOutbox_GatePass_Operation",
                table: "ErpSyncOutbox");

            migrationBuilder.DropIndex(
                name: "UX_ErpSyncOutbox_GatePass_Transaction_Operation",
                table: "ErpSyncOutbox");

            migrationBuilder.DropIndex(
                name: "UX_ErpSyncOutbox_Transaction_Profile_Operation",
                table: "ErpSyncOutbox");

            migrationBuilder.DropColumn(
                name: "ErpDocumentKind",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "ErpFlow",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "ErpOperationCode",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "ErpRecordNumber",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "GatePassNumber",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "MaterialNameSnapshot",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "SupplierNameSnapshot",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "TransferNumber",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "ConfigVersion",
                table: "ErpSyncOutbox");

            migrationBuilder.DropColumn(
                name: "GatePassNumber",
                table: "ErpSyncOutbox");

            migrationBuilder.AlterColumn<int>(
                name: "ErpIntegrationProfileId",
                table: "ErpSyncOutbox",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_ErpSyncOutbox_Transaction_Profile_Operation",
                table: "ErpSyncOutbox",
                columns: new[] { "WeighTransactionId", "ErpIntegrationProfileId", "OperationType" },
                unique: true);
        }
    }
}
