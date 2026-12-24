using FluentAssertions;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Tests.Entities;

public sealed class WeighTransactionCommercialDetailsTests
{
    [Fact]
    public void CreateFirstWeight_WithPurchaseOrderAndBagCount_StoresCommercialDetails()
    {
        var transaction = CreatePendingTransaction(purchaseOrderNumber: " PO00012 ", bagCount: 0);

        transaction.PurchaseOrderNumber.Should().Be("PO00012");
        transaction.BagCount.Should().Be(0);
    }

    [Fact]
    public void UpdatePendingCommercialDetails_WithNegativeBagCount_Throws()
    {
        var transaction = CreatePendingTransaction();

        var act = () => transaction.UpdatePendingCommercialDetails(null, -1);

        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*Bag Count cannot be negative*");
    }

    [Fact]
    public void UpdatePendingCommercialDetails_AfterCompletion_Throws()
    {
        var transaction = CreatePendingTransaction("PO00012", 2);
        transaction.CompleteSecondWeight(4200m, 1, null);

        var act = () => transaction.UpdatePendingCommercialDetails("PO00013", 3);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Only pending transactions can be edited.");
    }

    private static WeighTransaction CreatePendingTransaction(
        string? purchaseOrderNumber = null,
        int? bagCount = null)
    {
        return WeighTransaction.CreateFirstWeight(
            "26-00001",
            "WP CA-1234",
            DirectionType.GR,
            supplierId: 1,
            materialId: 2,
            transporterId: null,
            driverId: null,
            driverName: null,
            firstWeight: 14500m,
            isManualEntry: true,
            operatorId: 1,
            remarks: null,
            printMode: TicketPrintMode.Split,
            weighedAt: new DateTime(2026, 7, 22, 9, 30, 0),
            jobNo: null,
            purchaseOrderNumber: purchaseOrderNumber,
            bagCount: bagCount);
    }
}
