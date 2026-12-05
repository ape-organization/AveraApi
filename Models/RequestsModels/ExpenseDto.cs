namespace PharmacyAPI.Models.RequestsModels
{
    public class SaveExpenseDto
    {
        public decimal Amount { get; set; }

        public string Category { get; set; } = string.Empty;

        public string? Description { get; set; }

        /// <summary>
        /// Optional; defaults to now. A date without a time zone is
        /// read as business (Cairo) time.
        /// </summary>
        public DateTime? ExpenseDate { get; set; }
    }

    public class ExpenseDto
    {
        public int Id { get; set; }

        public DateTime ExpenseDate { get; set; }

        public decimal Amount { get; set; }

        public string Category { get; set; } = string.Empty;

        public string? Description { get; set; }

        public DateTime CreatedAt { get; set; }
    }

    public class ExpenseSummaryDto
    {
        public DateTime? From { get; set; }

        public DateTime? To { get; set; }

        public int Count { get; set; }

        public decimal Total { get; set; }

        public List<ExpenseCategoryTotalDto> ByCategory { get; set; } = new();
    }

    public class ExpenseCategoryTotalDto
    {
        public string Category { get; set; } = string.Empty;

        public int Count { get; set; }

        public decimal Total { get; set; }

        /// <summary>
        /// Share of the period's total expenses (0-100).
        /// </summary>
        public decimal Percentage { get; set; }
    }
}
