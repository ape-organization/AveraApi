using System.Text.Json.Serialization;

namespace PharmacyAPI.Models.RequestsModels
{
    /// <summary>
    /// What ABC ranks products by.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum AbcBasis
    {
        Revenue,
        Profit,
        Quantity
    }

    // =====================================================
    // CLASSIFICATION
    // =====================================================

    public class ProductClassificationDto
    {
        public int ProductId { get; set; }

        public string NameEn { get; set; } = string.Empty;

        public string NameAr { get; set; } = string.Empty;

        public string? ImageUrl { get; set; }

        public string? BrandName { get; set; }

        /// <summary>A, B or C.</summary>
        public string Abc { get; set; } = "C";

        /// <summary>X, Y or Z; null when there is no demand or too little history.</summary>
        public string? Xyz { get; set; }

        /// <summary>e.g. "AX"; "A-" when XYZ is not assigned.</summary>
        public string Class { get; set; } = string.Empty;

        /// <summary>Stable, Variable, Erratic, NoDemand or InsufficientHistory.</summary>
        public string DemandPattern { get; set; } = string.Empty;

        public decimal Revenue { get; set; }

        public decimal Profit { get; set; }

        public int QuantitySold { get; set; }

        /// <summary>This product's share of the ABC basis total (0..1).</summary>
        public double Share { get; set; }

        /// <summary>Cumulative share up to and including this product (0..1).</summary>
        public double CumulativeShare { get; set; }

        public int HistoryPeriods { get; set; }

        public double AverageDemandPerPeriod { get; set; }

        public double? CoefficientOfVariation { get; set; }

        public int Remaining { get; set; }

        public DateTime? LastSaleDate { get; set; }

        public DateTime? LastReceiptDate { get; set; }
    }

    public class ClassificationResultDto
    {
        public AbcBasis Basis { get; set; }

        public DateTime PeriodStart { get; set; }

        public DateTime PeriodEnd { get; set; }

        public int PeriodDays { get; set; }

        public List<ProductClassificationDto> Items { get; set; } = new();
    }

    public class ClassificationMatrixDto
    {
        public AbcBasis Basis { get; set; }

        public DateTime PeriodStart { get; set; }

        public DateTime PeriodEnd { get; set; }

        public decimal TotalRevenue { get; set; }

        public List<ClassificationCellDto> Cells { get; set; } = new();
    }

    public class ClassificationCellDto
    {
        public string Class { get; set; } = string.Empty;

        public int ProductCount { get; set; }

        public decimal Revenue { get; set; }

        public double ShareOfRevenue { get; set; }
    }

    // =====================================================
    // FORECAST & REORDER
    // =====================================================

    public class ProductForecastDto
    {
        public int ProductId { get; set; }

        public string NameEn { get; set; } = string.Empty;

        public string NameAr { get; set; } = string.Empty;

        public string? ImageUrl { get; set; }

        public string Class { get; set; } = string.Empty;

        public string DemandPattern { get; set; } = string.Empty;

        /// <summary>SES, Holt, Croston or None.</summary>
        public string Method { get; set; } = string.Empty;

        public int PeriodDays { get; set; }

        /// <summary>Expected demand for the next period.</summary>
        public double ForecastPerPeriod { get; set; }

        public List<ForecastPointDto> Forecast { get; set; } = new();

        public int Remaining { get; set; }

        /// <summary>How many days the remaining stock lasts; null if nothing sells.</summary>
        public double? DaysOfCover { get; set; }

        public double ServiceLevel { get; set; }

        public int SafetyStock { get; set; }

        public int ReorderPoint { get; set; }

        public bool NeedsReorder { get; set; }

        public int SuggestedOrderQuantity { get; set; }
    }

    public class ForecastPointDto
    {
        public DateTime PeriodStart { get; set; }

        public DateTime PeriodEnd { get; set; }

        public double Quantity { get; set; }
    }

    // =====================================================
    // SLOW MOVING STOCK (PROMOTION CANDIDATES)
    // =====================================================

    public class SlowMovingProductDto
    {
        public int ProductId { get; set; }

        public string NameEn { get; set; } = string.Empty;

        public string NameAr { get; set; } = string.Empty;

        public string? ImageUrl { get; set; }

        public string? BrandName { get; set; }

        public string Class { get; set; } = string.Empty;

        public int Remaining { get; set; }

        public decimal Price { get; set; }

        public decimal CostPrice { get; set; }

        public decimal CurrentDiscountPercentage { get; set; }

        /// <summary>Money tied up in this stock, at cost.</summary>
        public decimal StockValueAtCost { get; set; }

        public decimal StockValueAtPrice { get; set; }

        public DateTime? LastSaleDate { get; set; }

        public DateTime? FirstReceiptDate { get; set; }

        /// <summary>Days the held stock has not moved.</summary>
        public int DaysIdle { get; set; }

        public double? DaysOfCover { get; set; }

        /// <summary>NeverSold, NoRecentSales or Overstock.</summary>
        public string Reason { get; set; } = string.Empty;

        /// <summary>
        /// Largest discount that still sells at or above cost;
        /// null when the product has no cost price.
        /// </summary>
        public decimal? MaxDiscountWithoutLoss { get; set; }

        public decimal SuggestedDiscountPercentage { get; set; }
    }
}
