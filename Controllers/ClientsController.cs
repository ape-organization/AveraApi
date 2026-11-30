using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PharmacyAPI.Filters;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class ClientsController : ControllerBase
    {
        private readonly IClientService _clientService;

        public ClientsController(
            IClientService clientService)
        {
            _clientService = clientService;
        }

        // =====================================================
        // GET CLIENT BY PHONE (checkout autofill)
        // GET: api/clients/by-phone/01012345678
        //
        // Public, so it is rate limited per IP to stop anyone
        // from enumerating phone numbers to harvest addresses.
        // =====================================================

        [HttpGet("by-phone/{phone}")]
        [AllowAnonymous]
        [EnableRateLimiting(RateLimitPolicies.ClientLookup)]
        public async Task<IActionResult> GetByPhone(
            string phone,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(phone))
            {
                return BadRequest(new
                {
                    message = "رقم الهاتف مطلوب"
                });
            }

            var client = await _clientService.GetByPhone(
                phone,
                cancellationToken);

            if (client == null)
            {
                return NotFound(new
                {
                    message = "العميل غير متوفر"
                });
            }

            // Only the fields the checkout form needs.
            return Ok(new
            {
                client.Id,
                client.Name,
                client.PhoneNumber,
                client.governorate,
                client.Address,
                client.Email
            });
        }
    }
}
