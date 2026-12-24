using System.Reflection;
using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.Printing;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Jobs;
using TruckMate.Infrastructure.Persistence;
using TruckMate.Infrastructure.Tests.Persistence.LocalDb;

namespace TruckMate.Infrastructure.Tests.Erp.GatePass;

/// <summary>
/// The supplier and material names recorded with a Gate Pass transaction (ERP or operator supplied) are what the ticket data
/// carries - not the master row, which for a Gate Pass transaction is only an internal placeholder. Disposable LocalDB only;
/// the ticket layout and printing code are not touched (the worker's request builder is called directly, nothing is printed).
/// </summary>
[Collection(DisposableLocalDbCollection.Name)]
[SupportedOSPlatform("windows")]
public sealed class GatePassTransactionNamesTests
{
    private const string Vehicle = "WP CA-7777";
    private readonly DisposableLocalDbFixture _localDb;

    public GatePassTransactionNamesTests(DisposableLocalDbFixture localDb)
    {
        _localDb = localDb;
    }

    private static async Task<TicketPrintRequest> BuildTicketDataAsync(GatePassIntegrationEnvironment env, long transactionId)
    {
        await using var context = await env.Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync();
        var transaction = await context.WeighTransactions.Include(x => x.BagLines).Include(x => x.Remarks)
            .FirstAsync(x => x.Id == transactionId);
        var job = new TicketPrintJob(transaction.Id, transaction.TransactionNumber, TicketPrintLayout.SplitFirstPass,
            TicketPrintJobSource.ReprintFirstWeight, null);

        var method = typeof(TicketPrintJobWorker).GetMethod("BuildPrintRequestAsync", BindingFlags.NonPublic | BindingFlags.Static)
                     ?? throw new InvalidOperationException("The ticket request builder was not found.");
        var task = (Task<TicketPrintRequest>)method.Invoke(
            null, new object[] { context, transaction, new CompanyProfile("Consarc", "Yard", null, null, null, null), job, CancellationToken.None })!;
        return await task;
    }

    [Fact]
    public async Task TicketData_CarriesTheErpNames_NotTheMasterRowsTheTransactionPointsAt()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        var transaction = await env.CreateFirstWeightAsync(
            "26-00060", Vehicle, "GP/2026/00012", queueGross: false,
            supplierSnapshot: "Lanka Coir Exports (Pvt) Ltd", materialSnapshot: "Coconut Fibre Grade A");

        var ticket = await BuildTicketDataAsync(env, transaction.Id);

        ticket.Supplier.Should().Be("Lanka Coir Exports (Pvt) Ltd");
        ticket.Material.Should().Be("Coconut Fibre Grade A");
    }

    [Fact]
    public async Task TicketData_OfAnOrdinaryTransactionWithoutNameSnapshots_StillUsesTheMasterNames()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        var transaction = await env.CreateFirstWeightAsync(
            "26-00061", Vehicle, "GP/2026/00013", queueGross: false, supplierSnapshot: "", materialSnapshot: "");

        var ticket = await BuildTicketDataAsync(env, transaction.Id);

        ticket.Supplier.Should().Be("ABC Traders", "no snapshot: the master row names the party as before");
        ticket.Material.Should().Be("Cinnamon");
    }

    [Fact]
    public async Task TheStoredTransaction_KeepsTheErpNames_ForListsAndReports()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        var transaction = await env.CreateFirstWeightAsync(
            "26-00062", Vehicle, "GP/2026/00014", queueGross: false,
            supplierSnapshot: "Lanka Coir Exports (Pvt) Ltd", materialSnapshot: "Coconut Fibre Grade A");

        var stored = await env.TransactionAsync(transaction.Id);

        stored.SupplierNameSnapshot.Should().Be("Lanka Coir Exports (Pvt) Ltd");
        stored.MaterialNameSnapshot.Should().Be("Coconut Fibre Grade A");
    }
}
