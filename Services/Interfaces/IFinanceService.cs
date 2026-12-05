using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Models.Responses;

namespace PharmacyAPI.Services.Interfaces
{
    public interface IFinanceService
    {
        /// <summary>
        /// Cash on hand, money still to be collected and inventory value.
        /// </summary>
        Task<FinanceSummaryDto> GetSummary(
            CancellationToken cancellationToken = default);

        Task<InventoryValueDto> GetInventoryValue(
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Profit and loss for one month (defaults to the current month).
        /// </summary>
        Task<MonthlyReportDto> GetMonthlyReport(
            int? year = null,
            int? month = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// A month (defaults to last month) compared with the month before it.
        /// </summary>
        Task<MonthlyComparisonDto> CompareMonth(
            int? year = null,
            int? month = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// The last <paramref name="months"/> months, oldest first
        /// (without top products / category breakdown).
        /// </summary>
        Task<List<MonthlyReportDto>> GetMonthlyHistory(
            int months = 12,
            CancellationToken cancellationToken = default);

        Task<CashMovementDto> AddCashMovement(
            CreateCashMovementDto dto,
            CancellationToken cancellationToken = default);

        Task<PagedResponse<CashMovementDto>> GetCashMovements(
            int page = 1,
            int pageSize = 50,
            CancellationToken cancellationToken = default);

        Task<bool> DeleteCashMovement(
            int id,
            CancellationToken cancellationToken = default);
    }
}
