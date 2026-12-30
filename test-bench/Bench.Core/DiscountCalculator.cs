namespace Bench.Core;

public static class DiscountCalculator
{
    public static decimal Apply(decimal subtotal, bool isMember, bool hasCoupon)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(subtotal);

        if (hasCoupon)
        {
            return subtotal * 0.75m;
        }

        if (isMember)
        {
            return subtotal * 0.90m;
        }

        return subtotal;
    }
}
