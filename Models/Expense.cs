namespace PharmacyAPI.Models
{
    /// <summary>
    /// A business expense paid from the cash box
    /// (rent, salaries, shipping, ads, ...).
    /// </summary>
    public class Expense
    {
        public int Id { get; set; }

        /// <summary>
        /// When the expense was paid (UTC).
        /// </summary>
        public DateTime ExpenseDate { get; set; } = DateTime.UtcNow;

        public decimal Amount { get; set; }

        /// <summary>
        /// Free text, e.g. "إيجار" or "مرتبات". Used for grouping.
        /// </summary>
        public string Category { get; set; } = string.Empty;

        public string? Description { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
