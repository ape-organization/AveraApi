namespace PharmacyAPI.Models.RequestsModels
{
    public class CreateStockTransactionDto
    {
        public string? SupplierName { get; set; }

        public string? Notes { get; set; }

        /// <summary>
        /// False for opening stock or goods already paid for,
        /// so they don't reduce the cash in hand.
        /// </summary>
        public bool PaidFromCash { get; set; } = true;

        public List<StockTransactionItemRequest> Items { get; set; } = new();
    }

    public class StockTransactionItemRequest
    {
        public int ProductId { get; set; }

        public int Quantity { get; set; }

        public decimal? UnitCost { get; set; }
    }

    public class StockTransactionDto
    {
        public int Id { get; set; }

        public DateTime TransactionDate { get; set; }

        public string? SupplierName { get; set; }

        public string? Notes { get; set; }

        public bool PaidFromCash { get; set; }

        /// <summary>
        /// Sum of quantity x unit cost (the product's cost price
        /// when the line has no unit cost).
        /// </summary>
        public decimal TotalCost { get; set; }

        public List<StockTransactionItemDto> Items { get; set; } = new();
    }

    public class StockTransactionItemDto
    {
        public int Id { get; set; }

        public int ProductId { get; set; }

        public string ProductName { get; set; } = string.Empty;

        public int Quantity { get; set; }

        public decimal? UnitCost { get; set; }
    }

    public class ProductStockDto
    {
        public int ProductId { get; set; }

        public string NameEn { get; set; } = string.Empty;

        public string NameAr { get; set; } = string.Empty;

        public string? ImageUrl { get; set; }

        public ProductAvailability Availability { get; set; }

        /// <summary>
        /// Total quantity received through stock transactions.
        /// </summary>
        public int Received { get; set; }

        /// <summary>
        /// Total quantity in orders that are not cancelled.
        /// </summary>
        public int Sold { get; set; }

        public int Remaining { get; set; }
    }
}
