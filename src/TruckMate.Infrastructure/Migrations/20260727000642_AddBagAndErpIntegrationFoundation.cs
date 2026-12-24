using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TruckMate.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBagAndErpIntegrationFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PurchaseOrderNumber",
                table: "WeighTransactions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Code",
                table: "Suppliers",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ConflictStatus",
                table: "Suppliers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                table: "Suppliers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsErpManaged",
                table: "Suppliers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSyncedAtUtc",
                table: "Suppliers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedCode",
                table: "Suppliers",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Source",
                table: "Suppliers",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "Code",
                table: "Materials",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ConflictStatus",
                table: "Materials",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                table: "Materials",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsErpManaged",
                table: "Materials",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSyncedAtUtc",
                table: "Materials",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedCode",
                table: "Materials",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Source",
                table: "Materials",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("""
                UPDATE [Suppliers]
                SET [Code] = CONCAT(N'LEGACY-SUP-', RIGHT(CONCAT(N'000000', CONVERT(nvarchar(20), [Id])), 6)),
                    [NormalizedCode] = CONCAT(N'LEGACY-SUP-', RIGHT(CONCAT(N'000000', CONVERT(nvarchar(20), [Id])), 6)),
                    [Source] = 1,
                    [ConflictStatus] = 0,
                    [IsErpManaged] = 0
                WHERE [Code] IS NULL OR [NormalizedCode] IS NULL
                """);

            migrationBuilder.Sql("""
                UPDATE [Materials]
                SET [Code] = CONCAT(N'LEGACY-MAT-', RIGHT(CONCAT(N'000000', CONVERT(nvarchar(20), [Id])), 6)),
                    [NormalizedCode] = CONCAT(N'LEGACY-MAT-', RIGHT(CONCAT(N'000000', CONVERT(nvarchar(20), [Id])), 6)),
                    [Source] = 1,
                    [ConflictStatus] = 0,
                    [IsErpManaged] = 0
                WHERE [Code] IS NULL OR [NormalizedCode] IS NULL
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Code",
                table: "Suppliers",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "NormalizedCode",
                table: "Suppliers",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Code",
                table: "Materials",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "NormalizedCode",
                table: "Materials",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "Bags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    NormalizedCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    UnitWeightGrams = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Bags", x => x.Id);
                    table.CheckConstraint("CK_Bags_UnitWeightGrams", "[UnitWeightGrams] > 0");
                });

            migrationBuilder.CreateTable(
                name: "ErpIntegrationProfiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    SupplierGetEndpoint = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    MaterialGetEndpoint = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    TransactionPostEndpoint = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    SupplierHttpMethod = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    MaterialHttpMethod = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    TransactionHttpMethod = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ApiKeyHeaderName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    EncryptedApiKey = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RequestTimeoutSeconds = table.Column<int>(type: "int", nullable: false),
                    WorkerPollingSeconds = table.Column<int>(type: "int", nullable: false),
                    ProcessingRecoveryMinutes = table.Column<int>(type: "int", nullable: false),
                    MaxRetryCount = table.Column<int>(type: "int", nullable: false),
                    RetryDelay1Seconds = table.Column<int>(type: "int", nullable: false),
                    RetryDelay2Seconds = table.Column<int>(type: "int", nullable: false),
                    RetryDelay3Seconds = table.Column<int>(type: "int", nullable: false),
                    RetryDelay4Seconds = table.Column<int>(type: "int", nullable: false),
                    SupplierResponseMappingJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    MaterialResponseMappingJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TransactionRequestMappingJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SupplierHeadersJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    MaterialHeadersJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TransactionHeadersJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    OptionalFieldBehavior = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ErpIntegrationProfiles", x => x.Id);
                    table.CheckConstraint("CK_ErpIntegrationProfiles_MaxRetryCount", "[MaxRetryCount] >= 0");
                    table.CheckConstraint("CK_ErpIntegrationProfiles_ProcessingRecovery", "[ProcessingRecoveryMinutes] > 0");
                    table.CheckConstraint("CK_ErpIntegrationProfiles_RequestTimeout", "[RequestTimeoutSeconds] > 0");
                    table.CheckConstraint("CK_ErpIntegrationProfiles_RetryDelays", "[RetryDelay1Seconds] > 0 AND [RetryDelay2Seconds] > 0 AND [RetryDelay3Seconds] > 0 AND [RetryDelay4Seconds] > 0");
                    table.CheckConstraint("CK_ErpIntegrationProfiles_WorkerPolling", "[WorkerPollingSeconds] > 0");
                });

            migrationBuilder.CreateTable(
                name: "WeighTransactionBagDetails",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    WeighTransactionId = table.Column<long>(type: "bigint", nullable: false),
                    BagId = table.Column<int>(type: "int", nullable: true),
                    BagCodeSnapshot = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    BagNameSnapshot = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    BagCount = table.Column<int>(type: "int", nullable: true),
                    BagUnitWeightGrams = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    BagUnitWeightKilograms = table.Column<decimal>(type: "decimal(18,6)", nullable: true),
                    BagDeductionKilograms = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    ScaleNetWeightKilograms = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    FinalNetWeightKilograms = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WeighTransactionBagDetails", x => x.Id);
                    table.CheckConstraint("CK_WeighTransactionBagDetails_BagCount", "[BagCount] IS NULL OR [BagCount] >= 0");
                    table.CheckConstraint("CK_WeighTransactionBagDetails_BagDeduction", "[BagDeductionKilograms] >= 0");
                    table.CheckConstraint("CK_WeighTransactionBagDetails_FinalNet", "[FinalNetWeightKilograms] >= 0");
                    table.CheckConstraint("CK_WeighTransactionBagDetails_ScaleNet", "[ScaleNetWeightKilograms] >= 0");
                    table.ForeignKey(
                        name: "FK_WeighTransactionBagDetails_Bags_BagId",
                        column: x => x.BagId,
                        principalTable: "Bags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WeighTransactionBagDetails_WeighTransactions_WeighTransactionId",
                        column: x => x.WeighTransactionId,
                        principalTable: "WeighTransactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ErpSyncOutbox",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    WeighTransactionId = table.Column<long>(type: "bigint", nullable: false),
                    TransactionNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ErpIntegrationProfileId = table.Column<int>(type: "int", nullable: false),
                    OperationType = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    MaxRetryCount = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ProcessingStartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ExternalReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ExternalRecordId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PayloadSnapshot = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PayloadHash = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    LastStatusCode = table.Column<int>(type: "int", nullable: true),
                    LastErrorMessage = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    LastResponseSnapshot = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ProfileSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ErpSyncOutbox", x => x.Id);
                    table.CheckConstraint("CK_ErpSyncOutbox_AttemptCount", "[AttemptCount] >= 0");
                    table.CheckConstraint("CK_ErpSyncOutbox_MaxRetryCount", "[MaxRetryCount] >= 0");
                    table.ForeignKey(
                        name: "FK_ErpSyncOutbox_ErpIntegrationProfiles_ErpIntegrationProfileId",
                        column: x => x.ErpIntegrationProfileId,
                        principalTable: "ErpIntegrationProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ErpSyncOutbox_WeighTransactions_WeighTransactionId",
                        column: x => x.WeighTransactionId,
                        principalTable: "WeighTransactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ErpSyncAttemptHistories",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ErpSyncOutboxId = table.Column<long>(type: "bigint", nullable: false),
                    AttemptNumber = table.Column<int>(type: "int", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DurationMilliseconds = table.Column<long>(type: "bigint", nullable: true),
                    RequestPayloadSnapshot = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ResponseSnapshot = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    StatusCode = table.Column<int>(type: "int", nullable: true),
                    WasSuccessful = table.Column<bool>(type: "bit", nullable: false),
                    ErrorType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ErrorMessage = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    RetainUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ErpSyncAttemptHistories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ErpSyncAttemptHistories_ErpSyncOutbox_ErpSyncOutboxId",
                        column: x => x.ErpSyncOutboxId,
                        principalTable: "ErpSyncOutbox",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_Suppliers_NormalizedCode",
                table: "Suppliers",
                column: "NormalizedCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Materials_NormalizedCode",
                table: "Materials",
                column: "NormalizedCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Bags_NormalizedCode",
                table: "Bags",
                column: "NormalizedCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Bags_OnlyOneActive",
                table: "Bags",
                column: "IsActive",
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "UX_ErpIntegrationProfiles_OnlyOneActive",
                table: "ErpIntegrationProfiles",
                column: "IsActive",
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_ErpSyncAttemptHistories_Outbox_CreatedAt",
                table: "ErpSyncAttemptHistories",
                columns: new[] { "ErpSyncOutboxId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ErpSyncAttemptHistories_RetainUntilUtc",
                table: "ErpSyncAttemptHistories",
                column: "RetainUntilUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ErpSyncOutbox_CreatedAtUtc",
                table: "ErpSyncOutbox",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ErpSyncOutbox_ErpIntegrationProfileId",
                table: "ErpSyncOutbox",
                column: "ErpIntegrationProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_ErpSyncOutbox_NextAttemptAtUtc",
                table: "ErpSyncOutbox",
                column: "NextAttemptAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ErpSyncOutbox_ProcessingStartedAtUtc",
                table: "ErpSyncOutbox",
                column: "ProcessingStartedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ErpSyncOutbox_Status",
                table: "ErpSyncOutbox",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_ErpSyncOutbox_ExternalReference",
                table: "ErpSyncOutbox",
                column: "ExternalReference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ErpSyncOutbox_Transaction_Profile_Operation",
                table: "ErpSyncOutbox",
                columns: new[] { "WeighTransactionId", "ErpIntegrationProfileId", "OperationType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WeighTransactionBagDetails_BagId",
                table: "WeighTransactionBagDetails",
                column: "BagId");

            migrationBuilder.CreateIndex(
                name: "UX_WeighTransactionBagDetails_WeighTransactionId",
                table: "WeighTransactionBagDetails",
                column: "WeighTransactionId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ErpSyncAttemptHistories");

            migrationBuilder.DropTable(
                name: "WeighTransactionBagDetails");

            migrationBuilder.DropTable(
                name: "ErpSyncOutbox");

            migrationBuilder.DropTable(
                name: "Bags");

            migrationBuilder.DropTable(
                name: "ErpIntegrationProfiles");

            migrationBuilder.DropIndex(
                name: "UX_Suppliers_NormalizedCode",
                table: "Suppliers");

            migrationBuilder.DropIndex(
                name: "UX_Materials_NormalizedCode",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "PurchaseOrderNumber",
                table: "WeighTransactions");

            migrationBuilder.DropColumn(
                name: "Code",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "ConflictStatus",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "IsErpManaged",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "LastSyncedAtUtc",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "NormalizedCode",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "Code",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "ConflictStatus",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "IsErpManaged",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "LastSyncedAtUtc",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "NormalizedCode",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "Materials");
        }
    }
}
