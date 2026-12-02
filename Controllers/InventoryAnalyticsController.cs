using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class InventoryAnalyticsController : ControllerBase
    {
        private readonly IInventoryAnalyticsService _analyticsService;

        public InventoryAnalyticsController(IInventoryAnalyticsService analyticsService)
        {
            _analyticsService = analyticsService;
        }

        // =====================================================
        // ABC / XYZ CLASSIFICATION
        // GET: api/inventoryanalytics/classification
        // GET: api/inventoryanalytics/classification?basis=profit&class=AX
        // =====================================================

        [HttpGet("classification")]
        public async Task<ActionResult<ClassificationResultDto>> GetClassification(
            AbcBasis basis = AbcBasis.Revenue,
            [FromQuery(Name = "class")] string? classFilter = null,
            CancellationToken cancellationToken = default)
        {
            var result = await _analyticsService.GetClassification(
                basis,
                classFilter,
                cancellationToken);

            return Ok(result);
        }

        // =====================================================
        // ABC x XYZ MATRIX (dashboard summary)
        // GET: api/inventoryanalytics/matrix
        // =====================================================

        [HttpGet("matrix")]
        public async Task<ActionResult<ClassificationMatrixDto>> GetMatrix(
            AbcBasis basis = AbcBasis.Revenue,
            CancellationToken cancellationToken = default)
        {
            var result = await _analyticsService.GetMatrix(
                basis,
                cancellationToken);

            return Ok(result);
        }

        // =====================================================
        // FORECAST
        // GET: api/inventoryanalytics/forecast/5?horizon=8
        // =====================================================

        [HttpGet("forecast/{productId:int}")]
        public async Task<IActionResult> GetForecast(
            int productId,
            int horizon = 4,
            CancellationToken cancellationToken = default)
        {
            var result = await _analyticsService.GetForecast(
                productId,
                horizon,
                cancellationToken);

            if (result == null)
            {
                return NotFound(new
                {
                    message = "المنتج غير موجود"
                });
            }

            return Ok(result);
        }

        // =====================================================
        // REORDER SUGGESTIONS
        // GET: api/inventoryanalytics/reorder
        // =====================================================

        [HttpGet("reorder")]
        public async Task<ActionResult<List<ProductForecastDto>>> GetReorderSuggestions(
            CancellationToken cancellationToken = default)
        {
            var result = await _analyticsService.GetReorderSuggestions(
                cancellationToken);

            return Ok(result);
        }

        // =====================================================
        // SLOW MOVING STOCK (promotion candidates)
        // GET: api/inventoryanalytics/slow-moving
        // GET: api/inventoryanalytics/slow-moving?idleDays=30
        // =====================================================

        [HttpGet("slow-moving")]
        public async Task<ActionResult<List<SlowMovingProductDto>>> GetSlowMoving(
            int? idleDays = null,
            CancellationToken cancellationToken = default)
        {
            var result = await _analyticsService.GetSlowMoving(
                idleDays,
                cancellationToken);

            return Ok(result);
        }
    }
}
