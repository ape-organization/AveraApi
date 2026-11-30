using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PharmacyAPI.Filters;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class WebsiteVisitsController : ControllerBase
    {
        private readonly IWebsiteVisitService _service;

        public WebsiteVisitsController(IWebsiteVisitService service)
        {
            _service = service;
        }

        [HttpPost]
        [AllowAnonymous]
        [EnableRateLimiting(RateLimitPolicies.Visits)]
        public async Task<IActionResult> RecordVisit(
            [FromBody] WebsiteVisitDto request,
            CancellationToken cancellationToken)
        {
            await _service.RecordVisit(
                request.VisitorId,
                cancellationToken);

            return Ok();
        }

        [HttpGet("monthly")]
        [Authorize]
        public async Task<ActionResult<MonthlyVisitorsDto>> GetMonthlyVisitors(
            CancellationToken cancellationToken = default)
        {
            var result = await _service.GetCurrentMonthVisitors(cancellationToken);

            return Ok(result);
        }
    }
}
