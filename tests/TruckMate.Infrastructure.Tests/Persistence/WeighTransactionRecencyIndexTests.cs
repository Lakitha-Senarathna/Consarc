using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using TruckMate.Application.DTOs.Reports;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Persistence;
using TruckMate.Infrastructure.Persistence.Migrations;
using TruckMate.Infrastructure.Persistence.Repositories;

namespace TruckMate.Infrastructure.Tests.Persistence;

/// <summary>Release fix: Reprint / newest-first lists must be index-supported and shaped as SQL (WHERE + ORDER BY + TOP) with no tracking.</summary>
public sealed class WeighTransactionRecencyIndexTests
{
    private const string DateIndex = "IX_WeighTransactions_FirstWeightDateTimeUtc";
    private const string StatusDateIndex = "IX_WeighTransactions_Status_FirstWeightDateTimeUtc";

    // EF: IsDescending() with no arguments is stored as an empty list and means "every column descending".
    private static bool IsDescendingAt(IReadOnlyIndex index, int position) =>
        index.IsDescending is null ? false : index.IsDescending.Count == 0 || index.IsDescending[position];

    [Fact]
    public void Model_ContainsNewestFirstIndexesOnWeighTransactions()
    {
        using var context = CreateContext();
        // sort order is only kept in the design-time model (the runtime model drops it)
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(WeighTransaction))!;

        var dateIndex = entity.GetIndexes().Single(x => x.GetDatabaseName() == DateIndex);
        dateIndex.Properties.Select(p => p.Name).Should().Equal(nameof(WeighTransaction.FirstWeightDateTimeUtc));
        dateIndex.IsUnique.Should().BeFalse();
        IsDescendingAt(dateIndex, 0).Should().BeTrue();

        var statusDate = entity.GetIndexes().Single(x => x.GetDatabaseName() == StatusDateIndex);
        statusDate.Properties.Select(p => p.Name).Should().Equal(nameof(WeighTransaction.Status), nameof(WeighTransaction.FirstWeightDateTimeUtc));
        IsDescendingAt(statusDate, 0).Should().BeFalse();
        IsDescendingAt(statusDate, 1).Should().BeTrue();
    }

    [Fact]
    public void Migration_IsRegisteredAndCreatesAndDropsBothIndexes()
    {
        using var context = CreateContext();
        context.Database.GetMigrations().Should().Contain("20261109074754_AddWeighTransactionRecencyIndexes");

        var migration = new AddWeighTransactionRecencyIndexes();
        var up = migration.UpOperations.OfType<CreateIndexOperation>().ToList();
        up.Should().HaveCount(2);
        up.Should().OnlyContain(x => x.Table == "WeighTransactions" && !x.IsUnique);
        up.Single(x => x.Name == DateIndex).Columns.Should().Equal("FirstWeightDateTimeUtc");
        up.Single(x => x.Name == StatusDateIndex).Columns.Should().Equal("Status", "FirstWeightDateTimeUtc");

        migration.DownOperations.OfType<DropIndexOperation>().Select(x => x.Name).Should().BeEquivalentTo(DateIndex, StatusDateIndex);
    }

    [Fact]
    public void ReprintQuery_FiltersCompletedOrdersNewestFirstAndTakesInSql_WithoutTracking()
    {
        using var context = CreateContext();
        var query = BuildReportQuery(context, new TransactionReportFilter { Status = TransactionStatus.Completed, ReportType = TransactionReportType.AllTransactions });

        var limited = query.Take(50);
        var sql = limited.ToQueryString();

        sql.Should().Contain("TOP(");                                           // the row limit is part of the SQL
        sql.Should().Contain("WHERE [w].[Status] = ");                          // status filter in SQL, not in memory
        sql.Should().Contain("ORDER BY [w].[FirstWeightDateTimeUtc] DESC");     // newest first, index-supported
        limited.Expression.ToString().Should().Contain("AsNoTracking");         // read-only query, no change tracking
        sql.IndexOf("TOP(", StringComparison.Ordinal).Should().BeLessThan(sql.IndexOf("FROM [WeighTransactions]", StringComparison.Ordinal));
    }

    [Fact]
    public void TransactionListDateRange_FiltersInSqlOnFirstWeightDateTimeUtc()
    {
        using var context = CreateContext();
        var query = BuildReportQuery(context, new TransactionReportFilter
        {
            FromDateUtc = new DateTime(2026, 1, 1),
            ToDateUtc = new DateTime(2026, 1, 2),
            ReportType = TransactionReportType.AllTransactions
        });

        var sql = query.Take(100).ToQueryString();

        sql.Should().Contain("TOP(");
        sql.Should().Contain("[w].[FirstWeightDateTimeUtc] >= ");
        sql.Should().Contain("[w].[FirstWeightDateTimeUtc] <= ");
        sql.Should().Contain("ORDER BY [w].[FirstWeightDateTimeUtc] DESC");
    }

    private static IQueryable<WeighTransaction> BuildReportQuery(TruckMateDbContext context, TransactionReportFilter filter)
    {
        var repository = new WeighTransactionRepository(context);
        var method = typeof(WeighTransactionRepository).GetMethod("BuildReportQuery", BindingFlags.Instance | BindingFlags.NonPublic);
        method.Should().NotBeNull("the Reprint, report and list queries share this builder");
        return (IQueryable<WeighTransaction>)method!.Invoke(repository, new object[] { filter })!;
    }

    private static TruckMateDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<TruckMateDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=TruckMate_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        return new TruckMateDbContext(options);
    }
}
