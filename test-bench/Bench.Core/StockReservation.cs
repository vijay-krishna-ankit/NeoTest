namespace Bench.Core;

public static class StockReservation
{
    public static int Reserve(int available, int requested)
    {
        if (requested <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requested));
        }

        if (requested > available)
        {
            // Use this executable line for the Changed filter demonstration.
            throw new InvalidOperationException("Not enough items in stock.");
        }

        return available - requested;
    }
}
