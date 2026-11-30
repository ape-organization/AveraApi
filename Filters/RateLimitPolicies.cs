using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace PharmacyAPI.Filters
{
    /// <summary>
    /// Per-IP limits for the public endpoints that can be abused
    /// (sending SMS, guessing OTPs, scraping customer data, spamming orders).
    /// The limits are far above what a real customer would ever hit.
    /// </summary>
    public static class RateLimitPolicies
    {
        public const string Otp = "otp";
        public const string ClientLookup = "client-lookup";
        public const string CreateOrder = "create-order";
        public const string Visits = "visits";

        public static IServiceCollection AddAppRateLimiting(this IServiceCollection services)
        {
            return services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

                options.OnRejected = (context, cancellationToken) =>
                    new ValueTask(context.HttpContext.Response.WriteAsJsonAsync(
                        new { message = "طلبات كثيرة جدا، حاول مرة أخرى بعد قليل" },
                        cancellationToken));

                AddPerIp(options, Otp, permitLimit: 10, window: TimeSpan.FromMinutes(1));
                AddPerIp(options, ClientLookup, permitLimit: 30, window: TimeSpan.FromMinutes(1));
                AddPerIp(options, CreateOrder, permitLimit: 10, window: TimeSpan.FromMinutes(1));
                AddPerIp(options, Visits, permitLimit: 60, window: TimeSpan.FromMinutes(1));
            });
        }

        private static void AddPerIp(
            RateLimiterOptions options,
            string policyName,
            int permitLimit,
            TimeSpan window)
        {
            options.AddPolicy(policyName, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    // Real client IP (UseForwardedHeaders runs first in Program.cs).
                    httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitLimit,
                        Window = window,
                        QueueLimit = 0
                    }));
        }
    }
}
