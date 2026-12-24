using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TruckMate.Infrastructure.Persistence;

#nullable disable

namespace TruckMate.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TruckMateDbContext))]
[Migration("20261014015500_AddMultiBagAndQualityDeductions")]
public sealed class AddMultiBagAndQualityDeductions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Fail fast, before any schema or data change, on legacy rows whose arithmetic or
        // snapshot cannot be migrated faithfully. Nothing is clamped or repaired silently.
        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM dbo.WeighTransactionBagDetails
                       WHERE BagDeductionKilograms > ScaleNetWeightKilograms)
                THROW 51010, 'Legacy WeighTransactionBagDetails rows exist where BagDeductionKilograms exceeds ScaleNetWeightKilograms. Review and correct them manually before applying AddMultiBagAndQualityDeductions.', 1;
            IF EXISTS (SELECT 1 FROM dbo.WeighTransactionBagDetails
                       WHERE ABS(FinalNetWeightKilograms - (ScaleNetWeightKilograms - BagDeductionKilograms)) > 0.002)
                THROW 51011, 'Legacy WeighTransactionBagDetails rows exist where FinalNetWeightKilograms differs from ScaleNetWeightKilograms minus BagDeductionKilograms by more than rounding. Review them manually before applying AddMultiBagAndQualityDeductions.', 1;
            IF EXISTS (SELECT 1 FROM dbo.WeighTransactionBagDetails
                       WHERE BagCount > 0
                         AND (BagId IS NULL OR BagCodeSnapshot IS NULL OR BagNameSnapshot IS NULL
                              OR BagUnitWeightGrams IS NULL OR BagUnitWeightKilograms IS NULL))
                THROW 51012, 'Legacy WeighTransactionBagDetails rows exist with BagCount > 0 but an incomplete Bag snapshot. They cannot be converted to Bag lines; review them manually before applying AddMultiBagAndQualityDeductions.', 1;
            IF EXISTS (SELECT 1 FROM dbo.WeighTransactionBagDetails
                       WHERE ISNULL(BagCount, 0) = 0 AND BagDeductionKilograms <> 0)
                THROW 51013, 'Legacy WeighTransactionBagDetails rows exist with a Bag deduction but no Bag count. Review them manually before applying AddMultiBagAndQualityDeductions.', 1;
            """);

        migrationBuilder.DropIndex(name: "UX_Bags_OnlyOneActive", table: "Bags");

        // SQL Server rejects ALTER COLUMN (including a precision change) on a column referenced by a
        // CHECK constraint, so the two constraints are dropped first and recreated with identical rules.
        migrationBuilder.DropCheckConstraint(name: "CK_WeighTransactionBagDetails_BagDeduction", table: "WeighTransactionBagDetails");
        migrationBuilder.DropCheckConstraint(name: "CK_WeighTransactionBagDetails_FinalNet", table: "WeighTransactionBagDetails");

        migrationBuilder.AlterColumn<decimal>(
            name: "BagDeductionKilograms", table: "WeighTransactionBagDetails",
            type: "decimal(18,6)", nullable: false,
            oldClrType: typeof(decimal), oldType: "decimal(18,3)");
        migrationBuilder.AlterColumn<decimal>(
            name: "FinalNetWeightKilograms", table: "WeighTransactionBagDetails",
            type: "decimal(18,6)", nullable: false,
            oldClrType: typeof(decimal), oldType: "decimal(18,3)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_WeighTransactionBagDetails_BagDeduction", table: "WeighTransactionBagDetails",
            sql: "[BagDeductionKilograms] >= 0");
        migrationBuilder.AddCheckConstraint(
            name: "CK_WeighTransactionBagDetails_FinalNet", table: "WeighTransactionBagDetails",
            sql: "[FinalNetWeightKilograms] >= 0");

        migrationBuilder.AddColumn<decimal>(
            name: "NetAfterBagDeductionKilograms", table: "WeighTransactionBagDetails",
            type: "decimal(18,6)", nullable: false, defaultValue: 0m);
        migrationBuilder.AddColumn<int>(
            name: "QualityDeductionMode", table: "WeighTransactionBagDetails",
            type: "int", nullable: false, defaultValue: 0);
        migrationBuilder.AddColumn<decimal>(
            name: "QualityDeductionPercentage", table: "WeighTransactionBagDetails",
            type: "decimal(9,4)", nullable: true);
        migrationBuilder.AddColumn<decimal>(
            name: "QualityDeductionQuantityKilograms", table: "WeighTransactionBagDetails",
            type: "decimal(18,6)", nullable: true);
        migrationBuilder.AddColumn<decimal>(
            name: "QualityDeductionKilograms", table: "WeighTransactionBagDetails",
            type: "decimal(18,6)", nullable: false, defaultValue: 0m);

        migrationBuilder.CreateTable(
            name: "WeighTransactionBagLines",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                WeighTransactionId = table.Column<long>(type: "bigint", nullable: false),
                BagId = table.Column<int>(type: "int", nullable: false),
                BagCodeSnapshot = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                BagNameSnapshot = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Count = table.Column<int>(type: "int", nullable: false),
                BagUnitWeightGrams = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                BagUnitWeightKilograms = table.Column<decimal>(type: "decimal(18,6)", nullable: false),
                DeductionKilograms = table.Column<decimal>(type: "decimal(18,6)", nullable: false),
                IsFirstWeightLine = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                LastModifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                LastModifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WeighTransactionBagLines", x => x.Id);
                table.ForeignKey("FK_WeighTransactionBagLines_Bags_BagId", x => x.BagId,
                    "Bags", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_WeighTransactionBagLines_WeighTransactions_WeighTransactionId",
                    x => x.WeighTransactionId, "WeighTransactions", "Id",
                    onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("CK_WeighTransactionBagLines_Count", "[Count] > 0");
                table.CheckConstraint("CK_WeighTransactionBagLines_Deduction", "[DeductionKilograms] >= 0");
            });

        migrationBuilder.CreateIndex(
            name: "IX_WeighTransactionBagLines_BagId", table: "WeighTransactionBagLines", column: "BagId");
        migrationBuilder.CreateIndex(
            name: "IX_WeighTransactionBagLines_WeighTransactionId_BagId",
            table: "WeighTransactionBagLines", columns: new[] { "WeighTransactionId", "BagId" }, unique: true);

        // Legacy backfill rules (verified against the pre-multi-bag workflow):
        //  * A legacy WeighTransactionBagDetails row was written only by CompleteSecondWeight, so it
        //    exists only for Completed transactions. First Weight stored just WeighTransactions.BagCount
        //    (no Bag type), so pending legacy transactions have no detail row and nothing to convert.
        //  * Historical lines are therefore "selected at completion": IsFirstWeightLine = 0. Any line whose
        //    transaction is still Pending (not producible by the old workflow) is locked (= 1) defensively.
        //  * Bag snapshots are copied verbatim; current Bag master data is never read.
        //  * Legacy zero/NULL-count details get no line (Count > 0 is enforced); the detail row is kept.
        //  * Historical rows get no quality deduction. FinalNetWeightKilograms is never modified; the
        //    guards below keep both statements safe to re-run.
        migrationBuilder.Sql("""
            UPDATE dbo.WeighTransactionBagDetails
            SET NetAfterBagDeductionKilograms = ScaleNetWeightKilograms - BagDeductionKilograms
            WHERE NetAfterBagDeductionKilograms = 0
              AND QualityDeductionMode = 0
              AND QualityDeductionKilograms = 0;

            INSERT INTO dbo.WeighTransactionBagLines
                (WeighTransactionId, BagId, BagCodeSnapshot, BagNameSnapshot, [Count],
                 BagUnitWeightGrams, BagUnitWeightKilograms, DeductionKilograms,
                 IsFirstWeightLine, CreatedAtUtc, CreatedBy)
            SELECT d.WeighTransactionId, d.BagId, d.BagCodeSnapshot, d.BagNameSnapshot, d.BagCount,
                   d.BagUnitWeightGrams, d.BagUnitWeightKilograms, d.BagDeductionKilograms,
                   CASE WHEN wt.[Status] = 1 THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END,
                   d.CreatedAtUtc, d.CreatedBy
            FROM dbo.WeighTransactionBagDetails AS d
            INNER JOIN dbo.WeighTransactions AS wt ON wt.Id = d.WeighTransactionId
            WHERE d.BagId IS NOT NULL AND d.BagCount > 0
              AND d.BagCodeSnapshot IS NOT NULL AND d.BagNameSnapshot IS NOT NULL
              AND d.BagUnitWeightGrams IS NOT NULL AND d.BagUnitWeightKilograms IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM dbo.WeighTransactionBagLines AS l
                              WHERE l.WeighTransactionId = d.WeighTransactionId AND l.BagId = d.BagId);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF (SELECT COUNT(*) FROM dbo.Bags WHERE IsActive = 1) > 1
                THROW 51000, 'Deactivate extra Bag Types before reverting this migration.', 1;
            IF EXISTS (SELECT 1 FROM dbo.WeighTransactionBagDetails WHERE QualityDeductionMode <> 0)
                THROW 51001, 'Quality deductions exist; reverting would lose data.', 1;
            IF EXISTS (SELECT 1 FROM dbo.WeighTransactionBagLines
                       GROUP BY WeighTransactionId HAVING COUNT(*) > 1)
                THROW 51002, 'Multi-bag transactions exist; reverting would lose data.', 1;
            IF EXISTS (SELECT 1 FROM dbo.WeighTransactionBagDetails
                       WHERE BagDeductionKilograms <> ROUND(BagDeductionKilograms, 3)
                          OR FinalNetWeightKilograms <> ROUND(FinalNetWeightKilograms, 3))
                THROW 51003, 'Six-decimal weight values exist; reverting would lose precision.', 1;
            IF EXISTS (SELECT 1 FROM dbo.WeighTransactionBagLines AS l
                       INNER JOIN dbo.WeighTransactions AS wt ON wt.Id = l.WeighTransactionId
                       WHERE wt.[Status] = 1)
                THROW 51004, 'Pending transactions with Bag lines exist; reverting would lose their Bag types. Complete or cancel them first.', 1;

            -- Legacy readers expect the single-bag snapshot on the detail row. Rows completed with the
            -- multi-bag workflow carry it only on their (single, guarded above) Bag line.
            UPDATE d
            SET d.BagId = l.BagId,
                d.BagCodeSnapshot = l.BagCodeSnapshot,
                d.BagNameSnapshot = l.BagNameSnapshot,
                d.BagUnitWeightGrams = l.BagUnitWeightGrams,
                d.BagUnitWeightKilograms = l.BagUnitWeightKilograms
            FROM dbo.WeighTransactionBagDetails AS d
            INNER JOIN dbo.WeighTransactionBagLines AS l ON l.WeighTransactionId = d.WeighTransactionId
            WHERE d.BagId IS NULL;
            """);

        migrationBuilder.DropTable(name: "WeighTransactionBagLines");
        migrationBuilder.DropColumn(name: "NetAfterBagDeductionKilograms", table: "WeighTransactionBagDetails");
        migrationBuilder.DropColumn(name: "QualityDeductionMode", table: "WeighTransactionBagDetails");
        migrationBuilder.DropColumn(name: "QualityDeductionPercentage", table: "WeighTransactionBagDetails");
        migrationBuilder.DropColumn(name: "QualityDeductionQuantityKilograms", table: "WeighTransactionBagDetails");
        migrationBuilder.DropColumn(name: "QualityDeductionKilograms", table: "WeighTransactionBagDetails");

        // Same SQL Server restriction as in Up: drop the CHECK constraints around the precision change.
        migrationBuilder.DropCheckConstraint(name: "CK_WeighTransactionBagDetails_BagDeduction", table: "WeighTransactionBagDetails");
        migrationBuilder.DropCheckConstraint(name: "CK_WeighTransactionBagDetails_FinalNet", table: "WeighTransactionBagDetails");
        migrationBuilder.AlterColumn<decimal>(
            name: "BagDeductionKilograms", table: "WeighTransactionBagDetails",
            type: "decimal(18,3)", nullable: false,
            oldClrType: typeof(decimal), oldType: "decimal(18,6)");
        migrationBuilder.AlterColumn<decimal>(
            name: "FinalNetWeightKilograms", table: "WeighTransactionBagDetails",
            type: "decimal(18,3)", nullable: false,
            oldClrType: typeof(decimal), oldType: "decimal(18,6)");
        migrationBuilder.AddCheckConstraint(
            name: "CK_WeighTransactionBagDetails_BagDeduction", table: "WeighTransactionBagDetails",
            sql: "[BagDeductionKilograms] >= 0");
        migrationBuilder.AddCheckConstraint(
            name: "CK_WeighTransactionBagDetails_FinalNet", table: "WeighTransactionBagDetails",
            sql: "[FinalNetWeightKilograms] >= 0");
        migrationBuilder.CreateIndex(
            name: "UX_Bags_OnlyOneActive", table: "Bags", column: "IsActive",
            unique: true, filter: "[IsActive] = 1");
    }
}
