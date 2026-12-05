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
    public class FinanceController : ControllerBase
    {
        private readonly IFinanceService _financeService;

        public FinanceController(IFinanceService financeService)
        {
            _financeService = financeService;
        }

        // =====================================================
        // CASH ON HAND + PENDING COLLECTION + INVENTORY VALUE
        // GET: api/finance/summary
        // =====================================================

        [HttpGet("summary")]
        public async Task<ActionResult<FinanceSummaryDto>> GetSummary(
            CancellationToken cancellationToken)
        {
            var result = await _financeService.GetSummary(cancellationToken);

            return Ok(result);
        }

        // =====================================================
        // INVENTORY VALUE PER PRODUCT
        // GET: api/finance/inventory-value
        // =====================================================

        [HttpGet("inventory-value")]
        public async Task<ActionResult<InventoryValueDto>> GetInventoryValue(
            CancellationToken cancellationToken)
        {
            var result = await _financeService.GetInventoryValue(cancellationToken);

            return Ok(result);
        }

        // =====================================================
        // MONTHLY PROFIT & LOSS
        // GET: api/finance/monthly                 (this month)
        // GET: api/finance/monthly?year=2026&month=11
        // =====================================================

        [HttpGet("monthly")]
        public async Task<IActionResult> GetMonthlyReport(
            int? year = null,
            int? month = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var result = await _financeService.GetMonthlyReport(
                    year,
                    month,
                    cancellationToken);

                return Ok(result);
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
        // MONTH VS THE MONTH BEFORE
        // GET: api/finance/monthly/compare         (last month vs the one before)
        // GET: api/finance/monthly/compare?year=2026&month=12
        // =====================================================

        [HttpGet("monthly/compare")]
        public async Task<IActionResult> CompareMonth(
            int? year = null,
            int? month = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var result = await _financeService.CompareMonth(
                    year,
                    month,
                    cancellationToken);

                return Ok(result);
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
        // LAST N MONTHS (for charts)
        // GET: api/finance/monthly/history?months=12
        // =====================================================

        [HttpGet("monthly/history")]
        public async Task<ActionResult<List<MonthlyReportDto>>> GetMonthlyHistory(
            int months = 12,
            CancellationToken cancellationToken = default)
        {
            var result = await _financeService.GetMonthlyHistory(
                months,
                cancellationToken);

            return Ok(result);
        }

        // =====================================================
        // CASH MOVEMENTS (opening balance, deposit, withdrawal, adjustment)
        // POST: api/finance/cash-movements
        // =====================================================

        [HttpPost("cash-movements")]
        public async Task<IActionResult> AddCashMovement(
            [FromBody] CreateCashMovementDto dto,
            CancellationToken cancellationToken)
        {
            try
            {
                var result = await _financeService.AddCashMovement(
                    dto,
                    cancellationToken);

                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new
                {
                    message = ex.Message
                });
            }
        }

        // GET: api/finance/cash-movements
        [HttpGet("cash-movements")]
        public async Task<ActionResult<PagedResponse<CashMovementDto>>> GetCashMovements(
            int page = 1,
            int pageSize = 50,
            CancellationToken cancellationToken = default)
        {
            var result = await _financeService.GetCashMovements(
                page,
                pageSize,
                cancellationToken);

            return Ok(result);
        }

        // DELETE: api/finance/cash-movements/5
        [HttpDelete("cash-movements/{id:int}")]
        public async Task<IActionResult> DeleteCashMovement(
            int id,
            CancellationToken cancellationToken)
        {
            var deleted = await _financeService.DeleteCashMovement(
                id,
                cancellationToken);

            if (!deleted)
            {
                return NotFound(new
                {
                    message = "الحركه غير موجوده"
                });
            }

            return Ok(new
            {
                message = "تم حذف الحركه"
            });
        }
    }
}
