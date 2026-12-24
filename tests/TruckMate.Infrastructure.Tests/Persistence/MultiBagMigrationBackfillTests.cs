using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using TruckMate.Infrastructure.Persistence.Migrations;

namespace TruckMate.Infrastructure.Tests.Persistence;

/// <summary>
/// Contract tests over the operations emitted by AddMultiBagAndQualityDeductions. They pin the safety
/// properties of the T-SQL backfill (guards, snapshot-only copy, FinalNet preservation, rollback guards)
/// without needing a SQL Server instance. They do not execute the SQL; data-level verification still
/// needs a restored copy of a legacy database.
/// </summary>
public sealed class MultiBagMigrationBackfillTests
{
    private static readonly AddMultiBagAndQualityDeductions Subject = new();

    private static IReadOnlyList<MigrationOperation> Up => Subject.UpOperations;
    private static IReadOnlyList<MigrationOperation> Down => Subject.DownOperations;

    private static string[] SqlOf(IEnumerable<MigrationOperation> operations) =>
        operations.OfType<SqlOperation>().Select(x => x.Sql).ToArray();

    private static string BackfillSql => SqlOf(Up).Single(x => x.Contains("INSERT INTO dbo.WeighTransactionBagLines"));

    [Fact]
    public void Up_ValidatesLegacyData_BeforeAnySchemaOrDataMutation()
    {
        Up[0].Should().BeOfType<SqlOperation>();
        var validation = ((SqlOperation)Up[0]).Sql;

        validation.Should().Contain("THROW 51010").And.Contain("BagDeductionKilograms > ScaleNetWeightKilograms");
        validation.Should().Contain("THROW 51011");
        validation.Should().Contain("THROW 51012");
        validation.Should().Contain("THROW 51013");
        validation.Should().NotMatchRegex(@"(?i)\b(UPDATE|INSERT|DELETE)\b");
        Up.Skip(1).First().Should().BeOfType<DropIndexOperation>();
    }

    [Fact]
    public void Backfill_LegacyPositiveBag_CopiesImmutableSnapshotColumns()
    {
        var sql = BackfillSql;

        foreach (var column in new[]
        {
            "d.BagId", "d.BagCodeSnapshot", "d.BagNameSnapshot", "d.BagCount", "d.BagUnitWeightGrams",
            "d.BagUnitWeightKilograms", "d.BagDeductionKilograms", "d.CreatedAtUtc", "d.CreatedBy"
        })
        {
            sql.Should().Contain(column);
        }

        sql.Should().NotContain("dbo.Bags", "historical weights must come from the snapshot, never the Bag master");
    }

    [Fact]
    public void Backfill_IsFirstWeightLine_FollowsTransactionStatusNotAConstant()
    {
        var sql = BackfillSql;

        sql.Should().Contain("INNER JOIN dbo.WeighTransactions AS wt ON wt.Id = d.WeighTransactionId");
        sql.Should().Contain("WHEN wt.[Status] = 1 THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END");
    }

    [Fact]
    public void Backfill_ZeroCountOrIncompleteSnapshot_IsNotConvertedToALine()
    {
        var sql = BackfillSql;

        sql.Should().Contain("d.BagId IS NOT NULL AND d.BagCount > 0");
        sql.Should().Contain("d.BagUnitWeightKilograms IS NOT NULL");
    }

    [Fact]
    public void Backfill_IsGuardedAgainstDuplicateExecution()
    {
        var sql = BackfillSql;

        sql.Should().Contain("NOT EXISTS (SELECT 1 FROM dbo.WeighTransactionBagLines AS l");
        sql.Should().Contain("l.WeighTransactionId = d.WeighTransactionId AND l.BagId = d.BagId");
        Up.OfType<CreateIndexOperation>().Should().Contain(x =>
            x.Name == "IX_WeighTransactionBagLines_WeighTransactionId_BagId" &&
            x.IsUnique &&
            x.Columns.SequenceEqual(new[] { "WeighTransactionId", "BagId" }));
    }

    [Fact]
    public void Backfill_NeverRewritesFinalNetAndOnlyTouchesRowsStillAtDefaults()
    {
        var sql = BackfillSql;

        sql.Should().Contain("SET NetAfterBagDeductionKilograms = ScaleNetWeightKilograms - BagDeductionKilograms");
        sql.Should().NotMatchRegex(@"FinalNetWeightKilograms\s*=");
        sql.Should().NotMatchRegex(@"SET\s+Quality", "historical rows must not gain a quality deduction");
        sql.Should().Contain("QualityDeductionMode = 0").And.Contain("QualityDeductionKilograms = 0");
    }

    [Fact]
    public void Up_AddsQualityColumnsWithNoDeductionDefaults()
    {
        var columns = Up.OfType<AddColumnOperation>().Where(x => x.Table == "WeighTransactionBagDetails").ToList();

        columns.Single(x => x.Name == "QualityDeductionMode").DefaultValue.Should().Be(0);
        columns.Single(x => x.Name == "QualityDeductionKilograms").DefaultValue.Should().Be(0m);
        columns.Single(x => x.Name == "QualityDeductionPercentage").IsNullable.Should().BeTrue();
        columns.Single(x => x.Name == "QualityDeductionQuantityKilograms").IsNullable.Should().BeTrue();
    }

    [Fact]
    public void Up_BagLineForeignKeysAreRestrictAndSingleActiveIndexIsNotRestored()
    {
        var table = Up.OfType<CreateTableOperation>().Single(x => x.Name == "WeighTransactionBagLines");

        table.ForeignKeys.Should().HaveCount(2).And.OnlyContain(x => x.OnDelete == ReferentialAction.Restrict);
        Up.OfType<DropIndexOperation>().Should().Contain(x => x.Name == "UX_Bags_OnlyOneActive");
        Up.OfType<CreateIndexOperation>().Should().NotContain(x => x.Name == "UX_Bags_OnlyOneActive");
    }

    [Fact]
    public void Down_RefusesLossyRollback_BeforeDroppingAnything()
    {
        Down[0].Should().BeOfType<SqlOperation>();
        var guards = ((SqlOperation)Down[0]).Sql;

        foreach (var code in new[] { "51000", "51001", "51002", "51003", "51004" })
            guards.Should().Contain($"THROW {code}");

        Regex.Matches(guards, @"THROW 5100[0-4]").Count.Should().Be(5);
        Down.Skip(1).First().Should().BeOfType<DropTableOperation>();
    }

    [Fact]
    public void Down_RestoresSingleBagSnapshotOnLegacyDetailRows_AndOnlyThenRecreatesOneActiveIndex()
    {
        var guards = ((SqlOperation)Down[0]).Sql;

        guards.Should().Contain("UPDATE d").And.Contain("WHERE d.BagId IS NULL");
        Down.OfType<CreateIndexOperation>().Should().ContainSingle(x =>
            x.Name == "UX_Bags_OnlyOneActive" && x.IsUnique && x.Filter == "[IsActive] = 1");
        Down.OfType<AlterColumnOperation>().Should().OnlyContain(x => x.ColumnType == "decimal(18,3)");
    }

    private const string BagDeductionCheck = "CK_WeighTransactionBagDetails_BagDeduction";
    private const string FinalNetCheck = "CK_WeighTransactionBagDetails_FinalNet";

    private static int IndexOf(IReadOnlyList<MigrationOperation> operations, Func<MigrationOperation, bool> match) =>
        operations.Select((operation, index) => (operation, index)).First(x => match(x.operation)).index;

    [Theory]
    [InlineData("BagDeductionKilograms", BagDeductionCheck, "[BagDeductionKilograms] >= 0")]
    [InlineData("FinalNetWeightKilograms", FinalNetCheck, "[FinalNetWeightKilograms] >= 0")]
    public void Up_DropsCheckConstraintBeforeAlterColumn_AndRecreatesItAfterwardWithSameRule(
        string column, string constraint, string rule)
    {
        var drop = IndexOf(Up, x => x is DropCheckConstraintOperation d && d.Name == constraint);
        var alter = IndexOf(Up, x => x is AlterColumnOperation a && a.Name == column);
        var add = IndexOf(Up, x => x is AddCheckConstraintOperation c && c.Name == constraint);

        drop.Should().BeLessThan(alter);
        alter.Should().BeLessThan(add);
        ((AddCheckConstraintOperation)Up[add]).Sql.Should().Be(rule);
        ((AddCheckConstraintOperation)Up[add]).Table.Should().Be("WeighTransactionBagDetails");
    }

    [Fact]
    public void Up_ValidationAndConstraintHandling_PrecedeTheBackfill()
    {
        var validation = IndexOf(Up, x => x is SqlOperation s && s.Sql.Contains("THROW 51010"));
        var firstDrop = IndexOf(Up, x => x is DropCheckConstraintOperation);
        var lastAdd = Up.Select((operation, index) => (operation, index))
            .Last(x => x.operation is AddCheckConstraintOperation).index;
        var backfill = IndexOf(Up, x => x is SqlOperation s && s.Sql.Contains("INSERT INTO dbo.WeighTransactionBagLines"));

        validation.Should().Be(0);
        validation.Should().BeLessThan(firstDrop);
        lastAdd.Should().BeLessThan(backfill);
    }

    [Theory]
    [InlineData("BagDeductionKilograms", BagDeductionCheck, "[BagDeductionKilograms] >= 0")]
    [InlineData("FinalNetWeightKilograms", FinalNetCheck, "[FinalNetWeightKilograms] >= 0")]
    public void Down_DropsCheckConstraintBeforeAlterColumn_AndRecreatesItAfterwardWithSameRule(
        string column, string constraint, string rule)
    {
        var guards = IndexOf(Down, x => x is SqlOperation s && s.Sql.Contains("THROW 51000"));
        var drop = IndexOf(Down, x => x is DropCheckConstraintOperation d && d.Name == constraint);
        var alter = IndexOf(Down, x => x is AlterColumnOperation a && a.Name == column);
        var add = IndexOf(Down, x => x is AddCheckConstraintOperation c && c.Name == constraint);

        guards.Should().Be(0);
        guards.Should().BeLessThan(drop);
        drop.Should().BeLessThan(alter);
        alter.Should().BeLessThan(add);
        ((AddCheckConstraintOperation)Down[add]).Sql.Should().Be(rule);
    }
}
