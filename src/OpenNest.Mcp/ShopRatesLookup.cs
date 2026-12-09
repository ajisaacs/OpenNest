using System;
using OpenNest.Data;

namespace OpenNest.Mcp
{
    /// <summary>
    /// Supplies the shop rates an estimate prices with. Without one, <c>estimate_nest</c> reads the
    /// stored rates as the desktop does (<see cref="Desktop.Estimating.NestEstimator.LoadShopRates"/>),
    /// read only; tests and embedding hosts pass their own.
    /// </summary>
    public sealed class ShopRatesLookup
    {
        private readonly Func<ShopRates> load;

        public ShopRatesLookup(Func<ShopRates> load)
        {
            this.load = load ?? throw new ArgumentNullException(nameof(load));
        }

        /// <summary>The rates, read on each use.</summary>
        public ShopRates Load() => load();
    }
}
