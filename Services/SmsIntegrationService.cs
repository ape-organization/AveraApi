using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PharmacyAPI.Models.RequestsModels;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Services
{
    public class SmsIntegrationService : ISmsIntegrationService
    {
        private const int OtpLength = 6;
        private const string DefaultErrorEmail = "ereny.karam.noshy@gmail.com";

        // Used only if the provider's expiresAt is missing or unreasonable.
        private static readonly TimeSpan DefaultOtpLifetime = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);

        private const string CostCacheKey = "sms-cost-total";
        private static readonly TimeSpan CostCacheLifetime = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan CostRequestTimeout = TimeSpan.FromSeconds(15);

        private static readonly JsonSerializerOptions JsonOptions =
            new(JsonSerializerDefaults.Web);

        // Must be static: AddHttpClient<T> registers this service as transient,
        // so every request gets a new instance, but they all share one IMemoryCache.
        // The lock is only held for a few microseconds (no I/O inside it).
        private static readonly object OtpLock = new();

        private readonly HttpClient _httpClient;
        private readonly IMemoryCache _cache;
        private readonly IEmailService _emailService;
        private readonly ILogger<SmsIntegrationService> _logger;
        private readonly string _smsApiUrl;
        private readonly string _smsSenderId;
        private readonly string _smsSenderName;
        private readonly string _defaultCountryCode;
        private readonly string _errorEmail;

        public SmsIntegrationService(
            HttpClient httpClient,
            IConfiguration configuration,
            IMemoryCache cache,
            IEmailService emailService,
            ILogger<SmsIntegrationService> logger)
        {
            _httpClient = httpClient;
            _cache = cache;
            _emailService = emailService;
            _logger = logger;

            var link = configuration["SmsIntegration:Link"]
                ?? throw new InvalidOperationException(
                    "SmsIntegration:Link is not configured.");

            // Guarantees exactly one "/" between the base URL and the endpoint path.
            _smsApiUrl = link.TrimEnd('/') + "/";

            _smsSenderId = configuration["SmsIntegration:senderId"]
                ?? throw new InvalidOperationException(
                    "SmsIntegration:senderId is not configured.");

            _smsSenderName = configuration["SmsIntegration:senderName"]
                ?? throw new InvalidOperationException(
                    "SmsIntegration:senderName is not configured.");

            // Sent on every request to the SMS provider as "Authorization: Bearer <token>".
            // Set it outside source control (env var SmsIntegration__Token or user-secrets).
            var token = configuration["SmsIntegration:Token"];

            if (string.IsNullOrWhiteSpace(token))
            {
                throw new InvalidOperationException(
                    "SmsIntegration:Token is not configured.");
            }

            _httpClient.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token.Trim());

            // Optional settings with safe defaults.
            _defaultCountryCode = configuration["SmsIntegration:DefaultCountryCode"] ?? "20";
            _errorEmail = configuration["SmsIntegration:ErrorEmail"] ?? DefaultErrorEmail;
        }

        // ------------------------------------------------------------------
        // OTP (the provider generates, sends, stores and verifies the code;
        // we only remember which otpId belongs to which phone number)
        // ------------------------------------------------------------------

        public async Task<OtpSendResponse> SendOtpAsync(
            string phoneNumber,
            CancellationToken cancellationToken = default)
        {
            var normalizedPhone = NormalizePhone(phoneNumber);

            if (string.IsNullOrEmpty(normalizedPhone))
            {
                throw new ArgumentException("Phone number is required.", nameof(phoneNumber));
            }

            var otpKey = OtpKey(normalizedPhone);
            var cooldownKey = CooldownKey(normalizedPhone);

            // Check + set inside a lock so a double-tap can't send two codes.
            lock (OtpLock)
            {
                if (_cache.TryGetValue(cooldownKey, out _))
                {
                    throw new InvalidOperationException(
                        "Please wait before requesting another OTP.");
                }

                _cache.Set(cooldownKey, true, ResendCooldown);
            }

            try
            {
                // ASSUMPTION: endpoint and body field names are inferred from the
                // provider's response (phone, senderId, appName). Adjust if the
                // provider docs say otherwise.
                var request = new
                {
                    phone = phoneNumber,
                    senderId = _smsSenderName,
                    appName = _smsSenderName
                };

                using var response = await _httpClient.PostAsJsonAsync(
                    _smsApiUrl + "api/otp/send",
                    request,
                    cancellationToken);

                var json = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning(
                        "SMS provider returned {StatusCode} while sending OTP: {Response}",
                        (int)response.StatusCode,
                        json);

                    response.EnsureSuccessStatusCode();
                }

                var result = JsonSerializer.Deserialize<OtpSendResponse>(json, JsonOptions);

                if (result is null || string.IsNullOrWhiteSpace(result.OtpId))
                {
                    throw new InvalidOperationException(
                        "Invalid response received from SMS provider.");
                }

                // Keep the otpId until the provider says the code expires.
                // A resend creates a new otpId and replaces the old one.
                var ttl = result.ExpiresAt - DateTimeOffset.UtcNow;
                if (ttl <= TimeSpan.Zero || ttl > TimeSpan.FromHours(1))
                {
                    ttl = DefaultOtpLifetime;
                }

                _cache.Set(otpKey, result.OtpId, ttl);

                return result;
            }
            catch
            {
                // Let the user retry immediately.
                _cache.Remove(cooldownKey);
                throw;
            }
        }

        public async Task<OtpVerificationResult> VerifyOtpAsync(
            string phoneNumber,
            string enteredOtp,
            CancellationToken cancellationToken = default)
        {
            var normalizedPhone = NormalizePhone(phoneNumber);
            var otpKey = OtpKey(normalizedPhone);
            var code = NormalizeOtp(enteredOtp);

            if (!_cache.TryGetValue(otpKey, out string? otpId) || string.IsNullOrEmpty(otpId))
            {
                return Fail("OTP is invalid or expired.", 0);
            }

            if (code.Length != OtpLength)
            {
                // Don't spend a provider attempt on obviously malformed input.
                return Fail("Incorrect OTP.", 0);
            }

            using var response = await _httpClient.PostAsJsonAsync(
                _smsApiUrl + "api/otp/verify",
                new { otpId, code },
                cancellationToken);

            var json = await response.Content.ReadAsStringAsync(cancellationToken);

            OtpVerifyResponse? result = null;
            try
            {
                result = JsonSerializer.Deserialize<OtpVerifyResponse>(json, JsonOptions);
            }
            catch (JsonException)
            {
                // handled below
            }

            // The provider may answer 4xx for expired/locked codes, so a parsable
            // body with a status wins over the HTTP status code.
            if (result is null || string.IsNullOrWhiteSpace(result.Status))
            {
                _logger.LogWarning(
                    "SMS provider returned {StatusCode} while verifying OTP: {Response}",
                    (int)response.StatusCode,
                    json);

                response.EnsureSuccessStatusCode();

                throw new InvalidOperationException(
                    "Invalid response received from SMS provider.");
            }

            switch (result.Status.ToLowerInvariant())
            {
                case "verified" when result.Verified:
                    _cache.Remove(otpKey);
                    _cache.Remove(CooldownKey(normalizedPhone));

                    return new OtpVerificationResult
                    {
                        Success = true,
                        Message = "OTP verified successfully.",
                        AttemptsRemaining = result.AttemptsLeft
                    };

                case "pending":
                    return Fail("Incorrect OTP.", result.AttemptsLeft);

                case "expired":
                    _cache.Remove(otpKey);
                    return Fail("OTP is invalid or expired.", 0);

                case "locked":
                    _cache.Remove(otpKey);
                    return Fail("Too many incorrect attempts. Please request a new OTP.", 0);

                default:
                    _logger.LogWarning("Unexpected OTP verify status: {Response}", json);
                    return Fail("OTP is invalid or expired.", 0);
            }
        }


        // ------------------------------------------------------------------
        // Other SMS operations
        // ------------------------------------------------------------------

        public async Task<SmsResponse> SendMessageAsync(
            string phoneNumber,
            string message,
            CancellationToken cancellationToken = default)
        {
            var request = new
            {
                phone=phoneNumber,
               message= message,
                senderIdId = _smsSenderId
            };

            using var response = await _httpClient.PostAsJsonAsync(
                _smsApiUrl + "api/messages",
                request,
                cancellationToken);

            response.EnsureSuccessStatusCode();

            var smsResponse = await response.Content
                .ReadFromJsonAsync<SmsResponse>(JsonOptions, cancellationToken);

            if (smsResponse == null)
            {
                throw new InvalidOperationException(
                    "Invalid response received from SMS provider.");
            }

            return smsResponse;
        }

        public async Task<SmsCostResponse> getTotalCostAsync(
            CancellationToken cancellationToken = default)
        {
            // The provider endpoint can be slow, so the result is cached briefly:
            // dashboard visits don't need a real-time total.
            if (_cache.TryGetValue(CostCacheKey, out SmsCostResponse? cached)
                && cached is not null)
            {
                return cached;
            }

            var address = _smsApiUrl
                + "api/users/me/sender-ids";

            // Fail fast instead of waiting on the HttpClient default (100s),
            // which is longer than the gateway timeout and ends in a 504.
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(CostRequestTimeout);

            try
            {
                using var response = await _httpClient.GetAsync(address, timeoutCts.Token);

                response.EnsureSuccessStatusCode();

                // The provider returns an array with one entry per sender id.
                var senders = await response.Content
                    .ReadFromJsonAsync<SmsCostResponse[]>(JsonOptions, timeoutCts.Token);

                // Pick the configured sender (by id, falling back to name).
                var costResponse = senders?.FirstOrDefault(s =>
                        s.Id.ToString(CultureInfo.InvariantCulture) == _smsSenderId.Trim())
                    ?? senders?.FirstOrDefault(s =>
                        string.Equals(s.Name, _smsSenderName, StringComparison.OrdinalIgnoreCase));

                if (costResponse == null)
                {
                    throw new InvalidOperationException(
                        "Configured sender id was not found in the SMS provider response.");
                }

                _cache.Set(CostCacheKey, costResponse, CostCacheLifetime);

                return costResponse;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Our timeout fired (not the client disconnecting).
                _logger.LogWarning(
                    "SMS provider did not answer the total cost request within {Timeout}s.",
                    CostRequestTimeout.TotalSeconds);

                throw new TimeoutException(
                    "SMS provider did not respond in time.");
            }
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        private static string OtpKey(string normalizedPhone) => $"otp:{normalizedPhone}";

        private static string CooldownKey(string normalizedPhone) => $"otp-cooldown:{normalizedPhone}";

        /// <summary>
        /// Turns "+20 100 123 4567", "00201001234567", "01001234567" and
        /// "٠١٠٠١٢٣٤٥٦٧" into the same value "201001234567", so the cache key
        /// is identical no matter how the number was typed.
        /// </summary>
        private string NormalizePhone(string? input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(input.Length);

            foreach (var c in input)
            {
                if (char.IsDigit(c))
                {
                    var value = (int)char.GetNumericValue(c);

                    if (value is >= 0 and <= 9)
                    {
                        sb.Append((char)('0' + value));
                    }
                }
                // '+', spaces, dashes, brackets, etc. are ignored.
            }

            var digits = sb.ToString();

            if (digits.StartsWith("00", StringComparison.Ordinal))
            {
                digits = digits[2..];
            }
            else if (digits.StartsWith('0'))
            {
                digits = _defaultCountryCode + digits[1..];
            }

            return digits;
        }

        /// <summary>
        /// Converts Arabic-Indic / Persian digits to 0-9 and ignores spaces and dashes.
        /// Any other character makes the code invalid.
        /// </summary>
        private static string NormalizeOtp(string? input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(OtpLength);

            foreach (var c in input)
            {
                if (char.IsWhiteSpace(c) || c == '-')
                {
                    continue;
                }

                if (!char.IsDigit(c))
                {
                    return string.Empty;
                }

                var value = (int)char.GetNumericValue(c);

                if (value is < 0 or > 9)
                {
                    return string.Empty;
                }

                sb.Append((char)('0' + value));
            }

            return sb.ToString();
        }

        private static OtpVerificationResult Fail(string message, int attemptsRemaining) =>
            new()
            {
                Success = false,
                Message = message,
                AttemptsRemaining = attemptsRemaining
            };

        private async Task NotifyErrorAsync(string subject, string body)
        {
            try
            {
                await _emailService.SendEmailAsync(_errorEmail, subject, body);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send error notification email.");
            }
        }
    }
}
