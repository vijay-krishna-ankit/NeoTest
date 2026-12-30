using Bench.Shipping;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Bench.Tests;

[TestClass]
public sealed class ShippingTests
{
    [TestMethod, TestCategory("Smoke"), TestCategory("ShippingQuote")]
    public void AStandardOrderPaysTheBaseRate() =>
        Assert.AreEqual(6m, ShippingQuote.Calculate(25m, express: false, remote: false));

    [TestMethod, TestCategory("Full"), TestCategory("ShippingQuote")]
    public void RatesReflectShippingSpeedAndDestination()
    {
        Assert.AreEqual(0m, ShippingQuote.Calculate(70m, express: false, remote: false));
        Assert.AreEqual(12m, ShippingQuote.Calculate(70m, express: false, remote: true));
        Assert.AreEqual(16m, ShippingQuote.Calculate(70m, express: true, remote: false));
        Assert.AreEqual(25m, ShippingQuote.Calculate(70m, express: true, remote: true));
    }
}
