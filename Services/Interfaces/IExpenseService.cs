using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Models.Responses;

namespace PharmacyAPI.Services.Interfaces
{
    public interface IExpenseService
    {
        Task<ExpenseDto> CreateExpense(
            SaveExpenseDto dto,
            CancellationToken cancellationToken = default);

        Task<ExpenseDto?> UpdateExpense(
            int id,
            SaveExpenseDto dto,
            CancellationToken cancellationToken = default);

        Task<bool> DeleteExpense(
            int id,
            CancellationToken cancellationToken = default);

        Task<ExpenseDto?> GetExpense(
            int id,
            CancellationToken cancellationToken = default);

        Task<PagedResponse<ExpenseDto>> GetExpenses(
            DateTime? from = null,
            DateTime? to = null,
            string? category = null,
            int page = 1,
            int pageSize = 50,
            CancellationToken cancellationToken = default);

        Task<ExpenseSummaryDto> GetSummary(
            DateTime? from = null,
            DateTime? to = null,
            CancellationToken cancellationToken = default);

        Task<List<string>> GetCategories(
            CancellationToken cancellationToken = default);
    }
}
