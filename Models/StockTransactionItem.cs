namespace PharmacyAPI.Models
{
    public class StockTransactionItem
    {
        public int Id { get; set; }

        public int StockTransactionId { get; set; }

        public StockTransaction StockTransaction { get; set; } = null!;

        public int ProductId { get; set; }

        public Product Product { get; set; } = null!;

        public int Quantity { get; set; }

        /// <summary>
        /// Purchase cost per unit for this receipt (optional).
        /// </summary>
        public decimal? UnitCost { get; set; }
    }
}
