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
    public class StockController : ControllerBase
    {
        private readonly IStockService _stockService;

        public StockController(IStockService stockService)
        {
            _stockService = stockService;
        }

        // =====================================================
        // RECEIVE STOCK
        // POST: api/stock/transactions
        // =====================================================

        [HttpPost("transactions")]
        public async Task<IActionResult> ReceiveStock(
            [FromBody] CreateStockTransactionDto dto,
            CancellationToken cancellationToken)
        {
            try
            {
                var transaction = await _stockService.ReceiveStock(
                    dto,
                    cancellationToken);

                return CreatedAtAction(
                    nameof(GetTransaction),
                    new { id = transaction.Id },
                    transaction);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new
                {
                    message = ex.Message
                });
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
        // GET TRANSACTIONS
        // GET: api/stock/transactions
        // =====================================================

        [HttpGet("transactions")]
        public async Task<ActionResult<PagedResponse<StockTransactionDto>>> GetTransactions(
            int page = 1,
            int pageSize = 50,
            CancellationToken cancellationToken = default)
        {
            var result = await _stockService.GetTransactions(
                page,
                pageSize,
                cancellationToken);

            return Ok(result);
        }

        // =====================================================
        // GET TRANSACTION
        // GET: api/stock/transactions/5
        // =====================================================

        [HttpGet("transactions/{id:int}")]
        public async Task<IActionResult> GetTransaction(
            int id,
            CancellationToken cancellationToken)
        {
            var transaction = await _stockService.GetTransaction(
                id,
                cancellationToken);

            if (transaction == null)
            {
                return NotFound(new
                {
                    message = "عمليه الاستلام غير موجوده"
                });
            }

            return Ok(transaction);
        }

        // =====================================================
        // PAID FROM CASH (true = bought with cash box money,
        // false = opening stock / already paid)
        // PUT: api/stock/transactions/5/paid-from-cash   body: false
        // =====================================================

        [HttpPut("transactions/{id:int}/paid-from-cash")]
        public async Task<IActionResult> SetPaidFromCash(
            int id,
            [FromBody] bool paidFromCash,
            CancellationToken cancellationToken)
        {
            var updated = await _stockService.SetPaidFromCash(
                id,
                paidFromCash,
                cancellationToken);

            if (!updated)
            {
                return NotFound(new
                {
                    message = "عمليه الاستلام غير موجوده"
                });
            }

            return Ok(new
            {
                message = "تم التعديل بنجاح"
            });
        }

        // =====================================================
        // REMAINING STOCK
        // GET: api/stock/remaining
        // GET: api/stock/remaining?productId=5
        // =====================================================

        [HttpGet("remaining")]
        public async Task<ActionResult<List<ProductStockDto>>> GetRemainingStock(
            int? productId = null,
            CancellationToken cancellationToken = default)
        {
            var result = await _stockService.GetRemainingStock(
                productId,
                cancellationToken);

            return Ok(result);
        }
    }
}
