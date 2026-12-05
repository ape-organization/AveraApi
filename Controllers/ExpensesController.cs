using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Models.Responses;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class ExpensesController : ControllerBase
    {
        private readonly IExpenseService _expenseService;

        public ExpensesController(IExpenseService expenseService)
        {
            _expenseService = expenseService;
        }

        // =====================================================
        // ADD EXPENSE
        // POST: api/expenses
        // =====================================================

        [HttpPost]
        public async Task<IActionResult> CreateExpense(
            [FromBody] SaveExpenseDto dto,
            CancellationToken cancellationToken)
        {
            try
            {
                var expense = await _expenseService.CreateExpense(
                    dto,
                    cancellationToken);

                return CreatedAtAction(
                    nameof(GetExpense),
                    new { id = expense.Id },
                    expense);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new
                {
                    message = ex.Message
                });
            }
        }

        // =====================================================
        // LIST EXPENSES
        // GET: api/expenses?from=2026-11-01&to=2026-11-30&category=إيجار
        // =====================================================

        [HttpGet]
        public async Task<ActionResult<PagedResponse<ExpenseDto>>> GetExpenses(
            DateTime? from = null,
            DateTime? to = null,
            string? category = null,
            int page = 1,
            int pageSize = 50,
            CancellationToken cancellationToken = default)
        {
            var result = await _expenseService.GetExpenses(
                from,
                to,
                category,
                page,
                pageSize,
                cancellationToken);

            return Ok(result);
        }

        // =====================================================
        // SUMMARY (total + per category)
        // GET: api/expenses/summary?from=2026-11-01&to=2026-11-30
        // =====================================================

        [HttpGet("summary")]
        public async Task<ActionResult<ExpenseSummaryDto>> GetSummary(
            DateTime? from = null,
            DateTime? to = null,
            CancellationToken cancellationToken = default)
        {
            var result = await _expenseService.GetSummary(
                from,
                to,
                cancellationToken);

            return Ok(result);
        }

        // =====================================================
        // CATEGORIES USED SO FAR (for autocomplete)
        // GET: api/expenses/categories
        // =====================================================

        [HttpGet("categories")]
        public async Task<ActionResult<List<string>>> GetCategories(
            CancellationToken cancellationToken)
        {
            var result = await _expenseService.GetCategories(cancellationToken);

            return Ok(result);
        }

        // =====================================================
        // GET EXPENSE
        // GET: api/expenses/5
        // =====================================================

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetExpense(
            int id,
            CancellationToken cancellationToken)
        {
            var expense = await _expenseService.GetExpense(
                id,
                cancellationToken);

            if (expense == null)
            {
                return NotFound(new
                {
                    message = "المصروف غير موجود"
                });
            }

            return Ok(expense);
        }

        // =====================================================
        // UPDATE EXPENSE
        // PUT: api/expenses/5
        // =====================================================

        [HttpPut("{id:int}")]
        public async Task<IActionResult> UpdateExpense(
            int id,
            [FromBody] SaveExpenseDto dto,
            CancellationToken cancellationToken)
        {
            try
            {
                var expense = await _expenseService.UpdateExpense(
                    id,
                    dto,
                    cancellationToken);

                if (expense == null)
                {
                    return NotFound(new
                    {
                        message = "المصروف غير موجود"
                    });
                }

                return Ok(expense);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new
                {
                    message = ex.Message
                });
            }
        }

        // =====================================================
        // DELETE EXPENSE
        // DELETE: api/expenses/5
        // =====================================================

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> DeleteExpense(
            int id,
            CancellationToken cancellationToken)
        {
            var deleted = await _expenseService.DeleteExpense(
                id,
                cancellationToken);

            if (!deleted)
            {
                return NotFound(new
                {
                    message = "المصروف غير موجود"
                });
            }

            return Ok(new
            {
                message = "تم حذف المصروف"
            });
        }
    }
}
