namespace PharmacyAPI.Models.RequestsModels
{
    public class DashboardStatsDto
    {
        /// <summary>
        /// The month these stats cover (null for all-time totals).
        /// </summary>
        public int? Year { get; set; }

        public int? Month { get; set; }

        public int Orders { get; set; }

        public decimal Sales { get; set; }

        /// <summary>
        /// Gross profit: sales - cost of the goods sold.
        /// </summary>
        public decimal Gain { get; set; }

        public decimal Expenses { get; set; }

        /// <summary>
        /// Gain - Expenses.
        /// </summary>
        public decimal NetProfit { get; set; }

        public decimal AverageOrderValue { get; set; }
    }
}
