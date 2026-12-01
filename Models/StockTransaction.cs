namespace PharmacyAPI.Models
{
    /// <summary>
    /// A stock receipt: one delivery of goods that adds quantities
    /// to one or more products.
    /// </summary>
    public class StockTransaction
    {
        public int Id { get; set; }

        public DateTime TransactionDate { get; set; } = DateTime.UtcNow;

        public string? SupplierName { get; set; }

        public string? Notes { get; set; }

        public ICollection<StockTransactionItem> Items { get; set; }
            = new List<StockTransactionItem>();
    }
}
