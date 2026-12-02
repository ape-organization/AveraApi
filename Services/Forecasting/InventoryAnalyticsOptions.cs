namespace PharmacyAPI.Services.Forecasting
{
    /// <summary>
    /// Bound from the "InventoryAnalytics" section of appsettings.json.
    /// Every value has a sensible default, so the section is optional.
    /// </summary>
    public class InventoryAnalyticsOptions
    {
        /// <summary>How far back sales are analysed.</summary>
        public int LookbackDays { get; set; } = 365;

        /// <summary>
        /// Length of one demand period. Weekly, because the store has only
        /// a few months of history; monthly buckets would give too few points.
        /// </summary>
        public int PeriodDays { get; set; } = 7;

        /// <summary>
        /// Fewer periods than this and XYZ is not assigned
        /// (the coefficient of variation would be noise).
        /// </summary>
        public int MinHistoryPeriods { get; set; } = 8;

        // ABC: cumulative share of the total value.
        public double AThreshold { get; set; } = 0.80;
        public double BThreshold { get; set; } = 0.95;

        // XYZ: coefficient of variation.
        public double XThreshold { get; set; } = 0.5;
        public double YThreshold { get; set; } = 1.0;

        /// <summary>Supplier delivery time.</summary>
        public int LeadTimeDays { get; set; } = 7;

        /// <summary>How often stock is reviewed / reordered.</summary>
        public int ReviewPeriodDays { get; set; } = 14;

        // Target probability of not running out, per ABC class.
        public double ServiceLevelA { get; set; } = 0.95;
        public double ServiceLevelB { get; set; } = 0.90;
        public double ServiceLevelC { get; set; } = 0.85;

        /// <summary>Stock with no sale for this many days is slow moving.</summary>
        public int SlowMovingDays { get; set; } = 45;

        /// <summary>Stock that would last longer than this is overstock.</summary>
        public int OverstockCoverDays { get; set; } = 180;

        public int CacheMinutes { get; set; } = 10;
    }
}
