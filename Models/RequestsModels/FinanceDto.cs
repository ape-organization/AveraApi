using PharmacyAPI.Models;
using System.Text.Json.Serialization;

namespace PharmacyAPI.Models.RequestsModels
{
    // =========================================================
    // FINANCIAL POSITION (right now)
    // =========================================================

    public class FinanceSummaryDto
    {
        /// <summary>
        /// Money that should be in the cash box right now.
        /// </summary>
        public decimal CashOnHand { get; set; }

        public CashBreakdownDto Cash { get; set; } = new();

        /// <summary>
        /// Orders that are not cancelled and not collected yet
        /// (money still with the courier or the customer).
        /// </summary>
        public ReceivablesDto PendingCollection { get; set; } = new();

        public InventoryValueTotalsDto Inventory { get; set; } = new();

        /// <summary>
        /// Cash + pending collection + inventory at cost.
        /// </summary>
        public decimal TotalAssets { get; set; }

        /// <summary>
        /// Cash + pending collection + inventory at selling price.
        /// </summary>
        public decimal TotalAssetsAtSellingPrice { get; set; }

        /// <summary>
        /// Statuses counted as "money collected".
        /// </summary>
        public List<string> CollectedStatuses { get; set; } = new();

        public DateTime CalculatedAt { get; set; }
    }

    /// <summary>
    /// CashOnHand = OpeningBalance + Deposits - Withdrawals + Adjustments
    ///            + CollectedSales - StockPurchases - Expenses
    /// </summary>
    public class CashBreakdownDto
    {
        public decimal OpeningBalance { get; set; }

        public decimal Deposits { get; set; }

        /// <summary>Positive number, subtracted from cash.</summary>
        public decimal Withdrawals { get; set; }

        /// <summary>Signed.</summary>
        public decimal Adjustments { get; set; }

        public decimal CollectedSales { get; set; }

        public int CollectedOrders { get; set; }

        /// <summary>Stock receipts paid from cash.</summary>
        public decimal StockPurchases { get; set; }

        public decimal Expenses { get; set; }
    }

    public class ReceivablesDto
    {
        public int Orders { get; set; }

        public decimal Amount { get; set; }

        public List<StatusAmountDto> ByStatus { get; set; } = new();
    }

    public class StatusAmountDto
    {
        public string Status { get; set; } = string.Empty;

        public int Orders { get; set; }

        public decimal Amount { get; set; }
    }

    // =========================================================
    // INVENTORY VALUE
    // =========================================================

    public class InventoryValueTotalsDto
    {
        /// <summary>Products with remaining stock above zero.</summary>
        public int ProductsInStock { get; set; }

        public int Units { get; set; }

        public decimal ValueAtCost { get; set; }

        /// <summary>At the list price, before discounts.</summary>
        public decimal ValueAtPrice { get; set; }

        /// <summary>At the current price after discounts.</summary>
        public decimal ValueAtSellingPrice { get; set; }

        /// <summary>ValueAtSellingPrice - ValueAtCost.</summary>
        public decimal ExpectedProfit { get; set; }

        /// <summary>
        /// Products sold beyond what was received (only possible for
        /// "always available" products). Their stock counts as zero.
        /// </summary>
        public int OversoldProducts { get; set; }

        public int OversoldUnits { get; set; }
    }

    public class InventoryValueDto
    {
        public InventoryValueTotalsDto Totals { get; set; } = new();

        public List<ProductValueDto> Products { get; set; } = new();
    }

    public class ProductValueDto
    {
        public int ProductId { get; set; }

        public string NameEn { get; set; } = string.Empty;

        public string NameAr { get; set; } = string.Empty;

        public string? ImageUrl { get; set; }

        public ProductAvailability Availability { get; set; }

        public int Remaining { get; set; }

        public decimal CostPrice { get; set; }

        /// <summary>Price before discount.</summary>
        public decimal ListPrice { get; set; }

        /// <summary>Price after discount.</summary>
        public decimal SellingPrice { get; set; }

        public decimal ValueAtCost { get; set; }

        public decimal ValueAtSellingPrice { get; set; }

        /// <summary>Share of the total inventory value at cost (0-100).</summary>
        public decimal Percentage { get; set; }
    }

    // =========================================================
    // MONTHLY PROFIT & LOSS
    // =========================================================

    public class MonthlyReportDto
    {
        public int Year { get; set; }

        public int Month { get; set; }

        public int Orders { get; set; }

        public int CancelledOrders { get; set; }

        public int UnitsSold { get; set; }

        public decimal Sales { get; set; }

        /// <summary>Cost of the goods sold.</summary>
        public decimal CostOfGoods { get; set; }

        /// <summary>Sales - CostOfGoods.</summary>
        public decimal GrossProfit { get; set; }

        public decimal Expenses { get; set; }

        /// <summary>GrossProfit - Expenses.</summary>
        public decimal NetProfit { get; set; }

        /// <summary>NetProfit / Sales (0-100).</summary>
        public decimal NetMargin { get; set; }

        public decimal AverageOrderValue { get; set; }

        public decimal StockPurchases { get; set; }

        public int NewClients { get; set; }

        public List<ExpenseCategoryTotalDto> ExpensesByCategory { get; set; } = new();

        public List<TopProductDto> TopProducts { get; set; } = new();
    }

    /// <summary>
    /// A month next to the month before it, with % change
    /// (null when the previous value is zero).
    /// </summary>
    public class MonthlyComparisonDto
    {
        public MonthlyReportDto Current { get; set; } = new();

        public MonthlyReportDto Previous { get; set; } = new();

        public MonthlyChangeDto ChangePercent { get; set; } = new();
    }

    public class MonthlyChangeDto
    {
        public decimal? Orders { get; set; }

        public decimal? Sales { get; set; }

        public decimal? GrossProfit { get; set; }

        public decimal? Expenses { get; set; }

        public decimal? NetProfit { get; set; }

        public decimal? AverageOrderValue { get; set; }
    }

    public class TopProductDto
    {
        public int ProductId { get; set; }

        public string NameEn { get; set; } = string.Empty;

        public string NameAr { get; set; } = string.Empty;

        public int Quantity { get; set; }

        public decimal Sales { get; set; }

        public decimal Profit { get; set; }
    }

    // =========================================================
    // CASH MOVEMENTS
    // =========================================================

    public class CreateCashMovementDto
    {
        /// <summary>
        /// "OpeningBalance", "Deposit", "Withdrawal" or "Adjustment" (or 0-3).
        /// </summary>
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public CashMovementType Type { get; set; }

        /// <summary>
        /// Positive for every type except Adjustment, which may be
        /// negative (cash box has less than the system says).
        /// </summary>
        public decimal Amount { get; set; }

        public string? Notes { get; set; }

        public DateTime? MovementDate { get; set; }
    }

    public class CashMovementDto
    {
        public int Id { get; set; }

        public DateTime MovementDate { get; set; }

        public string Type { get; set; } = string.Empty;

        /// <summary>Signed: positive = in, negative = out.</summary>
        public decimal Amount { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedAt { get; set; }
    }
}
