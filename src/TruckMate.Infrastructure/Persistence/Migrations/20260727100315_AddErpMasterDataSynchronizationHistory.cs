using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TruckMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddErpMasterDataSynchronizationHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DefaultMaterialType",
                table: "ErpIntegrationProfiles",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ErpMasterDataSyncRuns",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MasterDataType = table.Column<int>(type: "int", nullable: false),
                    ErpIntegrationProfileId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    StartedByUserId = table.Column<long>(type: "bigint", nullable: false),
                    StartedByUsernameSnapshot = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ReceivedCount = table.Column<int>(type: "int", nullable: false),
                    ValidCount = table.Column<int>(type: "int", nullable: false),
                    InsertedCount = table.Column<int>(type: "int", nullable: false),
                    UpdatedCount = table.Column<int>(type: "int", nullable: false),
                    DeactivatedCount = table.Column<int>(type: "int", nullable: false),
                    ReactivatedCount = table.Column<int>(type: "int", nullable: false),
                    SkippedCount = table.Column<int>(type: "int", nullable: false),
                    ConflictCount = table.Column<int>(type: "int", nullable: false),
                    InvalidCount = table.Column<int>(type: "int", nullable: false),
                    ErrorSummary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    EndpointSnapshot = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ResponseMappingSnapshot = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DurationMilliseconds = table.Column<long>(type: "bigint", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ErpMasterDataSyncRuns", x => x.Id);
                    table.CheckConstraint("CK_ErpMasterDataSyncRuns_Counts", "[ReceivedCount] >= 0 AND [ValidCount] >= 0 AND [InsertedCount] >= 0 AND [UpdatedCount] >= 0 AND [DeactivatedCount] >= 0 AND [ReactivatedCount] >= 0 AND [SkippedCount] >= 0 AND [ConflictCount] >= 0 AND [InvalidCount] >= 0");
                });

            migrationBuilder.CreateTable(
                name: "ErpMasterDataSyncItems",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ErpMasterDataSyncRunId = table.Column<long>(type: "bigint", nullable: false),
                    SourceIndex = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<int>(type: "int", nullable: false),
                    ExternalId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    NormalizedCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    MaterialType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RemoteIsActive = table.Column<bool>(type: "bit", nullable: true),
                    ExistingLocalEntityId = table.Column<int>(type: "int", nullable: true),
                    ExistingSource = table.Column<int>(type: "int", nullable: true),
                    ExistingNameSnapshot = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ConflictResolution = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ErpMasterDataSyncItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ErpMasterDataSyncItems_ErpMasterDataSyncRuns_ErpMasterDataSyncRunId",
                        column: x => x.ErpMasterDataSyncRunId,
                        principalTable: "ErpMasterDataSyncRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ErpMasterDataSyncItems_Action",
                table: "ErpMasterDataSyncItems",
                column: "Action");

            migrationBuilder.CreateIndex(
                name: "IX_ErpMasterDataSyncItems_ErpMasterDataSyncRunId",
                table: "ErpMasterDataSyncItems",
                column: "ErpMasterDataSyncRunId");

            migrationBuilder.CreateIndex(
                name: "IX_ErpMasterDataSyncItems_NormalizedCode",
                table: "ErpMasterDataSyncItems",
                column: "NormalizedCode");

            migrationBuilder.CreateIndex(
                name: "IX_ErpMasterDataSyncRuns_ErpIntegrationProfileId",
                table: "ErpMasterDataSyncRuns",
                column: "ErpIntegrationProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_ErpMasterDataSyncRuns_StartedByUserId",
                table: "ErpMasterDataSyncRuns",
                column: "StartedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ErpMasterDataSyncRuns_Status",
                table: "ErpMasterDataSyncRuns",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ErpMasterDataSyncRuns_Type_StartedAtUtc",
                table: "ErpMasterDataSyncRuns",
                columns: new[] { "MasterDataType", "StartedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ErpMasterDataSyncItems");

            migrationBuilder.DropTable(
                name: "ErpMasterDataSyncRuns");

            migrationBuilder.DropColumn(
                name: "DefaultMaterialType",
                table: "ErpIntegrationProfiles");
        }
    }
}
