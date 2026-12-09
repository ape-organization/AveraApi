using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Tests.Infrastructure;

public sealed record SentEmail(string To, string Subject, string Body);

/// <summary>Collects e-mails instead of sending them.</summary>
public sealed class FakeEmailService : IEmailService
{
    public ConcurrentQueue<SentEmail> Sent { get; } = new();

    public Task SendEmailAsync(string to, string subject, string body)
    {
        Sent.Enqueue(new SentEmail(to, subject, body));
        return Task.CompletedTask;
    }

    /// <summary>Order e-mails are fire-and-forget, so wait for them briefly.</summary>
    public async Task<SentEmail?> WaitFor(Func<SentEmail, bool> match)
    {
        for (var i = 0; i < 50; i++)
        {
            var found = Sent.FirstOrDefault(match);
            if (found != null) return found;
            await Task.Delay(100);
        }

        return null;
    }
}

public sealed record SentSms(string PhoneNumber, string Message);

/// <summary>State the fake provider keeps for one OTP.</summary>
public sealed class FakeOtp(string code, DateTimeOffset expiresAt)
{
    public string Code { get; } = code;

    public DateTimeOffset ExpiresAt { get; } = expiresAt;

    public int Attempts { get; set; }

    public string Status { get; set; } = "pending";
}

/// <summary>
/// Plays the SMS provider: records every message and answers like the
/// real API. <see cref="Fail"/> makes the next calls fail with a 500.
/// </summary>
public sealed class FakeSmsHandler : HttpMessageHandler
{
    public ConcurrentQueue<SentSms> Sent { get; } = new();

    public ConcurrentDictionary<string, FakeOtp> Otps { get; } = new();

    public bool Fail { get; set; }

    public int CostRequests;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (Fail)
            return new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("provider down")
            };

        var path = request.RequestUri!.AbsolutePath;

        if (request.Method == HttpMethod.Post && path == "/api/sms/send")
        {
            var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement;
            var phone = json.GetProperty("phoneNumber").GetString()!;
            var message = json.GetProperty("message").GetString()!;

            Sent.Enqueue(new SentSms(phone, message));

            return Json(new
            {
                id = Sent.Count,
                senderId = "TEST",
                phoneNumber = phone,
                message,
                encoding = "UCS2",
                smsPartCount = 1,
                status = "Sent",
                createdAt = DateTime.UtcNow.ToString("O")
            });
        }

        if (request.Method == HttpMethod.Post && path.EndsWith("/api/otp/send"))
        {
            var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement;
            var phone = json.GetProperty("phone").GetString()!;
            var code = Random.Shared.Next(100000, 1000000).ToString();
            var otpId = Guid.NewGuid().ToString();
            var expiresAt = DateTimeOffset.UtcNow.AddMinutes(5);

            Otps[otpId] = new FakeOtp(code, expiresAt);
            Sent.Enqueue(new SentSms(phone, $"OTP: {code}"));

            return Json(new
            {
                otpId,
                phone,
                senderId = "Avera",
                appName = "Avera",
                expiresAt,
                status = "pending",
                error = (string?)null
            });
        }

        if (request.Method == HttpMethod.Post && path.EndsWith("/api/otp/verify"))
        {
            var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement;
            var otpId = json.GetProperty("otpId").GetString()!;
            var code = json.GetProperty("code").GetString()!;

            if (!Otps.TryGetValue(otpId, out var otp))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            string status;
            if (otp.Status == "verified") status = "locked";
            else if (otp.ExpiresAt <= DateTimeOffset.UtcNow) status = "expired";
            else if (otp.Attempts >= 5) status = "locked";
            else if (otp.Code == code) status = otp.Status = "verified";
            else
            {
                otp.Attempts++;
                status = otp.Attempts >= 5 ? "locked" : "pending";
            }

            return Json(new
            {
                otpId,
                verified = status == "verified",
                status,
                attemptsLeft = Math.Max(0, 5 - otp.Attempts),
                message = status
            });
        }

        if (request.Method == HttpMethod.Get && path.EndsWith("/api/users/me/sender-ids"))
        {
            Interlocked.Increment(ref CostRequests);
            return Json(new object[]
            {
                new { credit = 42, id = 1, name = "My Order", services = new[] { "messages" } }
            });
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    // HttpClientFactory disposes expired handlers; this one is shared for the whole run.
    protected override void Dispose(bool disposing) { }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
    };
}
