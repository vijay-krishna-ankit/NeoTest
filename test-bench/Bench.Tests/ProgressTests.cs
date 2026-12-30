using Bench.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Bench.Tests;

[TestClass]
public sealed class ProgressTests
{
    [TestMethod, TestCategory("LongRunning"), TestCategory("StockReservation")]
    public void ReservationIsCorrectBeforeLongOperation() =>
        Assert.AreEqual(2, StockReservation.Reserve(5, 3));

    [TestMethod, TestCategory("LongRunning"), TestCategory("StockReservation")]
    public async Task ReservationRemainsCorrectAfterLongOperation()
    {
        // Kept out of the normal Full and Smoke scenarios so routine runs stay fast.
        await Task.Delay(TimeSpan.FromSeconds(18));
        Assert.AreEqual(2, StockReservation.Reserve(5, 3));
    }
}
