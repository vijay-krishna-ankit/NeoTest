namespace Bench.Shipping;

public static class ShippingQuote
{
    public static decimal Calculate(decimal subtotal, bool express, bool remote)
    {
        if (express)
        {
            if (remote)
            {
                return 25m;
            }

            return 16m;
        }

        if (remote)
        {
            return 12m;
        }

        if (subtotal >= 50m)
        {
            return 0m;
        }

        return 6m;
    }
}
