using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Models.Responses;
using PharmacyAPI.Services.Interfaces;
using System.Linq.Expressions;

namespace PharmacyAPI.Services
{
    public class ExpenseService : IExpenseService
    {
        private const int MaxPageSize = 100;

        private readonly PharmacyDbContext _context;
        private readonly BusinessClock _clock;

        public ExpenseService(
            PharmacyDbContext context,
            BusinessClock clock)
        {
            _context = context;
            _clock = clock;
        }

        // =====================================================
        // CREATE / UPDATE / DELETE
        // =====================================================

        public async Task<ExpenseDto> CreateExpense(
            SaveExpenseDto dto,
            CancellationToken cancellationToken = default)
        {
            ValidateExpense(dto);

            var expense = new Expense
            {
                CreatedAt = DateTime.UtcNow
            };

            Apply(expense, dto);

            _context.Expenses.Add(expense);

            await _context.SaveChangesAsync(cancellationToken);

            return (await GetExpense(expense.Id, cancellationToken))!;
        }

        public async Task<ExpenseDto?> UpdateExpense(
            int id,
            SaveExpenseDto dto,
            CancellationToken cancellationToken = default)
        {
            ValidateExpense(dto);

            var expense = await _context.Expenses
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

            if (expense == null)
                return null;

            Apply(expense, dto);

            await _context.SaveChangesAsync(cancellationToken);

            return await GetExpense(id, cancellationToken);
        }

        public async Task<bool> DeleteExpense(
            int id,
            CancellationToken cancellationToken = default)
        {
            var deleted = await _context.Expenses
                .Where(x => x.Id == id)
                .ExecuteDeleteAsync(cancellationToken);

            return deleted > 0;
        }

        private void Apply(Expense expense, SaveExpenseDto dto)
        {
            expense.Amount = RoundMoney(dto.Amount);
            expense.Category = dto.Category.Trim();
            expense.Description = NormalizeOptional(dto.Description);

            expense.ExpenseDate = dto.ExpenseDate.HasValue
                ? _clock.ToUtc(dto.ExpenseDate.Value)
                : DateTime.UtcNow;
        }

        private static void ValidateExpense(SaveExpenseDto dto)
        {
            if (dto == null)
                throw new InvalidOperationException("بيانات المصروف غير متوفره.");

            if (dto.Amount <= 0)
                throw new InvalidOperationException(
                    "قيمه المصروف يجب ان تكون اكبر من الصفر.");

            if (string.IsNullOrWhiteSpace(dto.Category))
                throw new InvalidOperationException("نوع المصروف مطلوب.");

            if (dto.Category.Trim().Length > 100)
                throw new InvalidOperationException(
                    "نوع المصروف يجب الا يزيد عن 100 حرف.");

            if (dto.Description?.Trim().Length > 500)
                throw new InvalidOperationException(
                    "الوصف يجب الا يزيد عن 500 حرف.");
        }

        // =====================================================
        // READ
        // =====================================================

        public Task<ExpenseDto?> GetExpense(
            int id,
            CancellationToken cancellationToken = default)
        {
            return _context.Expenses
                .AsNoTracking()
                .Where(x => x.Id == id)
                .Select(ExpenseProjection)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<PagedResponse<ExpenseDto>> GetExpenses(
            DateTime? from = null,
            DateTime? to = null,
            string? category = null,
            int page = 1,
            int pageSize = 50,
            CancellationToken cancellationToken = default)
        {
            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

            var query = Filter(from, to);

            if (!string.IsNullOrWhiteSpace(category))
            {
                var trimmed = category.Trim();
                query = query.Where(x => x.Category == trimmed);
            }

            var totalCount = await query.CountAsync(cancellationToken);

            var items = await query
                .OrderByDescending(x => x.ExpenseDate)
                .ThenByDescending(x => x.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(ExpenseProjection)
                .ToListAsync(cancellationToken);

            var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);

            return new PagedResponse<ExpenseDto>
            {
                Items = items,
                Page = page,
                PageSize = pageSize,
                TotalCount = totalCount,
                TotalPages = totalPages,
                HasMore = page < totalPages
            };
        }

        public async Task<ExpenseSummaryDto> GetSummary(
            DateTime? from = null,
            DateTime? to = null,
            CancellationToken cancellationToken = default)
        {
            var byCategory = await SumByCategory(
                Filter(from, to),
                cancellationToken);

            return new ExpenseSummaryDto
            {
                From = from,
                To = to,
                Count = byCategory.Sum(x => x.Count),
                Total = byCategory.Sum(x => x.Total),
                ByCategory = byCategory
            };
        }

        public Task<List<string>> GetCategories(
            CancellationToken cancellationToken = default)
        {
            return _context.Expenses
                .AsNoTracking()
                .Select(x => x.Category)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// Totals per category, largest first, with each category's share.
        /// Shared with the monthly finance report.
        /// </summary>
        internal static async Task<List<ExpenseCategoryTotalDto>> SumByCategory(
            IQueryable<Expense> expenses,
            CancellationToken cancellationToken)
        {
            var rows = await expenses
                .GroupBy(x => x.Category)
                .Select(g => new ExpenseCategoryTotalDto
                {
                    Category = g.Key,
                    Count = g.Count(),
                    Total = g.Sum(x => x.Amount)
                })
                .OrderByDescending(x => x.Total)
                .ToListAsync(cancellationToken);

            var total = rows.Sum(x => x.Total);

            foreach (var row in rows)
            {
                row.Percentage = total > 0
                    ? Math.Round(row.Total / total * 100, 1)
                    : 0;
            }

            return rows;
        }

        // =====================================================
        // HELPERS
        // =====================================================

        // "to" is inclusive: a date-only value covers that whole day.
        private IQueryable<Expense> Filter(DateTime? from, DateTime? to)
        {
            var query = _context.Expenses.AsNoTracking();

            if (from.HasValue)
            {
                var start = _clock.ToUtc(from.Value);
                query = query.Where(x => x.ExpenseDate >= start);
            }

            if (to.HasValue)
            {
                var end = to.Value.TimeOfDay == TimeSpan.Zero
                    ? _clock.ToUtc(to.Value.AddDays(1))
                    : _clock.ToUtc(to.Value).AddTicks(1);

                query = query.Where(x => x.ExpenseDate < end);
            }

            return query;
        }

        private static decimal RoundMoney(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static string? NormalizeOptional(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static readonly Expression<Func<Expense, ExpenseDto>> ExpenseProjection =
            x => new ExpenseDto
            {
                Id = x.Id,
                ExpenseDate = x.ExpenseDate,
                Amount = x.Amount,
                Category = x.Category,
                Description = x.Description,
                CreatedAt = x.CreatedAt
            };
    }
}
