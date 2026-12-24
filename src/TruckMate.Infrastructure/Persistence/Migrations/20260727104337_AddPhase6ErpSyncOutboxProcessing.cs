using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TruckMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPhase6ErpSyncOutboxProcessing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CanonicalTransactionSnapshotJson",
                table: "ErpSyncOutbox",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "EncryptedCredentialSnapshot",
                table: "ErpSyncOutbox",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ManualRetryCount",
                table: "ErpSyncOutbox",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_ErpSyncOutbox_Status_NextAttempt_CreatedAt",
                table: "ErpSyncOutbox",
                columns: new[] { "Status", "NextAttemptAtUtc", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ErpSyncOutbox_Status_ProcessingStarted",
                table: "ErpSyncOutbox",
                columns: new[] { "Status", "ProcessingStartedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ErpSyncOutbox_Status_NextAttempt_CreatedAt",
                table: "ErpSyncOutbox");

            migrationBuilder.DropIndex(
                name: "IX_ErpSyncOutbox_Status_ProcessingStarted",
                table: "ErpSyncOutbox");

            migrationBuilder.DropColumn(
                name: "CanonicalTransactionSnapshotJson",
                table: "ErpSyncOutbox");

            migrationBuilder.DropColumn(
                name: "EncryptedCredentialSnapshot",
                table: "ErpSyncOutbox");

            migrationBuilder.DropColumn(
                name: "ManualRetryCount",
                table: "ErpSyncOutbox");
        }
    }
}
