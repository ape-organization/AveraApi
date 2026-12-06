using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Tests.Infrastructure;

namespace PharmacyAPI.Tests.Api;

[Collection(ApiCollection.Name)]
public partial class SmsAndVisitsTests(ApiFactory api)
{
    [GeneratedRegex(@"\d{6}")]
    private static partial Regex SixDigits();

    private async Task<string> SendOtp(HttpClient client, string phone)
    {
        var before = api.Sms.Sent.Count;
        await client.PostAsJsonAsync("/api/sms/send-otp", new { phoneNumber = phone }).Expect(HttpStatusCode.OK);

        var sms = api.Sms.Sent.Skip(before).Single(s => s.PhoneNumber == phone);
        return SixDigits().Match(sms.Message).Value;
    }

    private static string Unique() => "010" + Random.Shared.Next(10_000_000, 99_999_999);

    [Fact]
    public async Task Otp_happy_path_accepts_any_phone_format_and_arabic_digits()
    {
        using var client = api.CreateAnonymousClient();
        var phone = Unique();

        var otp = await SendOtp(client, phone);
        Assert.Equal(6, otp.Length);

        // Wrong code first.
        var wrong = await (await client.PostAsJsonAsync("/api/sms/verify-otp", new { phoneNumber = phone, otp = "000000" == otp ? "111111" : "000000" })
            .Expect(HttpStatusCode.BadRequest)).ReadJson();
        Assert.Equal(4, wrong.Int("attemptsRemaining"));

        // Same number written as +20..., code typed with Arabic-Indic digits.
        var arabic = string.Concat(otp.Select(c => (char)('٠' + (c - '0'))));
        var international = "+20 " + phone[1..];

        var ok = await (await client.PostAsJsonAsync("/api/sms/verify-otp", new { phoneNumber = international, otp = arabic })
            .Expect(HttpStatusCode.OK)).ReadJson();
        Assert.True(ok.Bool("success"));

        // A code works only once.
        await client.PostAsJsonAsync("/api/sms/verify-otp", new { phoneNumber = phone, otp }).Expect(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Otp_cooldown_and_attempt_limit()
    {
        using var client = api.CreateAnonymousClient();
        var phone = Unique();

        var otp = await SendOtp(client, phone);

        // Asking again right away is refused.
        await client.PostAsJsonAsync("/api/sms/send-otp", new { phoneNumber = phone }).Expect(HttpStatusCode.BadRequest);

        var bad = otp == "999999" ? "888888" : "999999";
        for (var i = 0; i < 4; i++)
            await client.PostAsJsonAsync("/api/sms/verify-otp", new { phoneNumber = phone, otp = bad }).Expect(HttpStatusCode.BadRequest);

        var locked = await (await client.PostAsJsonAsync("/api/sms/verify-otp", new { phoneNumber = phone, otp = bad })
            .Expect(HttpStatusCode.BadRequest)).ReadJson();
        Assert.Contains("Too many", locked.Str("message"));

        // Even the right code no longer works.
        await client.PostAsJsonAsync("/api/sms/verify-otp", new { phoneNumber = phone, otp }).Expect(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Provider_failure_returns_502_and_allows_an_immediate_retry()
    {
        using var client = api.CreateAnonymousClient();
        var phone = Unique();

        api.Sms.Fail = true;
        try
        {
            await client.PostAsJsonAsync("/api/sms/send-otp", new { phoneNumber = phone }).Expect(HttpStatusCode.BadGateway);
        }
        finally
        {
            api.Sms.Fail = false;
        }

        var otp = await SendOtp(client, phone);
        await client.PostAsJsonAsync("/api/sms/verify-otp", new { phoneNumber = phone, otp }).Expect(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Otp_requires_a_phone_number()
    {
        using var client = api.CreateAnonymousClient();
        await client.PostAsJsonAsync("/api/sms/send-otp", new { phoneNumber = "" }).Expect(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Admin_sms_endpoints()
    {
        using var anon = api.CreateAnonymousClient();
        await anon.PostAsJsonAsync("/api/sms/send-message", new { phoneNumber = "01000000000" }).Expect(HttpStatusCode.Unauthorized);

        using var admin = api.CreateAdminClient();
        await admin.PostAsJsonAsync("/api/sms/send-message", new { phoneNumber = "01000000000" }).Expect(HttpStatusCode.OK);

        var cost = await (await admin.GetAsync("/api/sms/cost").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(42, cost.GetProperty("data").Int("totalSmsPartCount"));

        var requests = api.Sms.CostRequests;
        await admin.GetAsync("/api/sms/cost").Expect(HttpStatusCode.OK);
        Assert.Equal(requests, api.Sms.CostRequests); // served from cache
    }

    [Fact]
    public async Task Website_visits_count_each_visitor_once_per_day()
    {
        using var admin = api.CreateAdminClient();
        var before = (await (await admin.GetAsync("/api/websitevisits/monthly").Expect(HttpStatusCode.OK)).ReadJson()).Int("visitors");

        using var anon = api.CreateAnonymousClient();
        var visitor = Guid.NewGuid().ToString();

        await anon.PostAsJsonAsync("/api/websitevisits", new { visitorId = visitor }).Expect(HttpStatusCode.OK);
        await anon.PostAsJsonAsync("/api/websitevisits", new { visitorId = visitor }).Expect(HttpStatusCode.OK);
        await anon.PostAsJsonAsync("/api/websitevisits", new { visitorId = new string('x', 101) }).Expect(HttpStatusCode.OK); // ignored

        var rows = await api.Db(db => db.websiteVisits.CountAsync(v => v.VisitorId == visitor));
        Assert.Equal(1, rows);

        var after = (await (await admin.GetAsync("/api/websitevisits/monthly").Expect(HttpStatusCode.OK)).ReadJson()).Int("visitors");
        Assert.Equal(before + 1, after);
    }
}
