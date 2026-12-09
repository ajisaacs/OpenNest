using System;
using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Mcp
{
    /// <summary>
    /// Supplies the shop rates an estimate prices with. The server registers one reading the
    /// stored rates as the desktop does (<see cref="From"/>); tests and embedding hosts pass their own.
    /// </summary>
    public sealed class ShopRatesLookup
    {
        private readonly Func<(ShopRates Rates, ShopRatesStatus Status)> load;

        /// <param name="load">The rates, always read as <see cref="ShopRatesStatus.Ok"/>.</param>
        public ShopRatesLookup(Func<ShopRates> load)
        {
            ArgumentNullException.ThrowIfNull(load);
            this.load = () => (load(), ShopRatesStatus.Ok);
        }

        private ShopRatesLookup(Func<(ShopRates Rates, ShopRatesStatus Status)> load)
        {
            this.load = load;
        }

        /// <summary>The rates, read on each use.</summary>
        public ShopRates Load() => load().Rates;

        /// <summary>The rates, read on each use, and whether they were read, missing or unreadable.</summary>
        public ShopRates Load(out ShopRatesStatus status)
        {
            var (rates, read) = load();
            status = read;
            return rates;
        }

        /// <summary>
        /// The rates <paramref name="settings"/> reads (<see cref="MachineSettingsSource.LoadShopRates"/>):
        /// the nest server's in Database mode, from the source's copy of the shared settings (re-read
        /// only when stale; the last copy read while the server cannot be reached), else this PC's
        /// shop-rates.json. Never writes the rates; a missing or unreadable document gives no rates.
        /// </summary>
        public static ShopRatesLookup From(MachineSettingsSource settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            return new ShopRatesLookup(() =>
            {
                var rates = settings.LoadShopRates(out var status);
                return (rates, status);
            });
        }
    }
}
