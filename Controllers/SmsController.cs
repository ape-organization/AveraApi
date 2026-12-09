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
    public class SmsController : ControllerBase
    {
        private readonly ISmsIntegrationService _smsService;
        private readonly ILogger<SmsController> _logger;

        public SmsController(
            ISmsIntegrationService smsService,
            ILogger<SmsController> logger)
        {
            _smsService = smsService;
            _logger = logger;
        }

        // ============================================================
        // VERIFY OTP (public, used by the checkout)
        // ============================================================

        [HttpPost("verify-otp")]
        [AllowAnonymous]
        [EnableRateLimiting(RateLimitPolicies.Otp)]
        public async Task<IActionResult> VerifyOtp(
            SmsRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                var result = await _smsService.VerifyOtpAsync(
                    request.PhoneNumber,
                    request.Otp,
                    cancellationToken);

                if (!result.Success)
                    return BadRequest(result);

                return Ok(result);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
            {
                return ProviderFailed(ex);
            }
        }

        // ============================================================
        // SEND OTP (public, used by the checkout)
        // ============================================================

        [HttpPost("send-otp")]
        [AllowAnonymous]
        [EnableRateLimiting(RateLimitPolicies.Otp)]
        public async Task<IActionResult> SendOtp(
            [FromBody] SmsRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                var result = await _smsService.SendOtpAsync(
                    request.PhoneNumber,
                    cancellationToken);

                return Ok(new
                {
                    success = true,
                    message = "OTP sent successfully.",
                    data = result
                });
            }
            // Cooldown ("please wait") and missing phone number.
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                return BadRequest(new
                {
                    success = false,
                    message = ex.Message
                });
            }
            catch (HttpRequestException ex)
            {
                return ProviderFailed(ex);
            }
        }

        // ============================================================
        // SEND NORMAL MESSAGE (admin only: every SMS costs money)
        // ============================================================

        [HttpPost("send-message")]
        [Authorize]
        public async Task<IActionResult> SendMessage(
            [FromBody] SmsRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                var result = await _smsService.SendMessageAsync(
                    request.PhoneNumber,
                    "test",
                    cancellationToken);

                return Ok(new
                {
                    success = true,
                    message = "SMS sent successfully.",
                    data = result
                });
            }
            catch (HttpRequestException ex)
            {
                return ProviderFailed(ex);
            }
        }

        // ============================================================
        // SMS TOTAL COST (admin dashboard)
        // ============================================================

        [HttpGet("cost")]
        [Authorize]
        public async Task<IActionResult> GetTotalCost(CancellationToken cancellationToken)
        {
            try
            {
                var result = await _smsService.getTotalCostAsync(cancellationToken);

                return Ok(new
                {
                    success = true,
                    message = "SMS total cost retrieved successfully.",
                    data = result
                });
            }
            catch (TimeoutException)
            {
                return StatusCode(
                    StatusCodes.Status504GatewayTimeout,
                    new
                    {
                        success = false,
                        message = "SMS provider did not respond in time."
                    });
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
            {
                return ProviderFailed(ex);
            }
        }

        // Provider details go to the log, not to the client.
        private ObjectResult ProviderFailed(Exception ex)
        {
            _logger.LogError(ex, "SMS provider request failed.");

            return StatusCode(
                StatusCodes.Status502BadGateway,
                new
                {
                    success = false,
                    message = "SMS provider request failed."
                });
        }
    }
}
