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

        /// <summary>
        /// Whether the goods were paid from the cash box. False for
        /// opening stock or goods that were already paid for, so
        /// they don't reduce the cash in hand.
        /// </summary>
        public bool PaidFromCash { get; set; } = true;

        public ICollection<StockTransactionItem> Items { get; set; }
            = new List<StockTransactionItem>();
    }
}
