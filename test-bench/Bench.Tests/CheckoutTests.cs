using Bench.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace Bench.Tests;

[TestClass]
public sealed class CheckoutTests
{
    [TestMethod, TestCategory("Smoke"), TestCategory("DiscountCalculator")]
    public void ARegularOrderKeepsItsSubtotal() =>
        Assert.AreEqual(100m, DiscountCalculator.Apply(100m, isMember: false, hasCoupon: false));

    [TestMethod, TestCategory("Full"), TestCategory("DiscountCalculator")]
    public void DiscountsApplyToMembersAndCoupons()
    {
        Assert.AreEqual(90m, DiscountCalculator.Apply(100m, isMember: true, hasCoupon: false));
        Assert.AreEqual(75m, DiscountCalculator.Apply(100m, isMember: false, hasCoupon: true));
    }

    [TestMethod, TestCategory("Smoke"), TestCategory("StockReservation")]
    public void AReservationReturnsTheRemainingStock() =>
        Assert.AreEqual(2, StockReservation.Reserve(5, 3));

    [TestMethod, TestCategory("Full"), TestCategory("StockReservation")]
    public void AReservationRejectsInvalidRequests()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => StockReservation.Reserve(5, 0));
        Assert.ThrowsExactly<InvalidOperationException>(() => StockReservation.Reserve(5, 6));
    }

    [TestMethod, TestCategory("Smoke"), TestCategory("ReceiptLabels")]
    public void TheReceiptHasATotalLabel() =>
        Assert.AreEqual("Order total", ReceiptLabels.TotalLabel());

    [TestMethod, TestCategory("IntentionalFailure"), TestCategory("StockReservation")]
    public void AnOversoldOrderFailsAtTheProductionThrowSite()
    {
        if (Environment.GetEnvironmentVariable("NEOTEST_BENCH_FAIL") != "1")
        {
            Assert.Inconclusive("Run the Failure scenario to enable this demonstration.");
        }

        // Let the production exception reach MSTest so TRX contains both source frames.
        StockReservation.Reserve(2, 5);
    }
}
