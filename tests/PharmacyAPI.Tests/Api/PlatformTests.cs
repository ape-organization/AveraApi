using System.Net;
using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Tests.Infrastructure;

namespace PharmacyAPI.Tests.Api;

[Collection(ApiCollection.Name)]
public class PlatformTests(ApiFactory api)
{
    [Fact]
    public async Task All_migrations_are_applied_and_the_model_matches_them()
    {
        var pending = await api.Db(db => db.Database.GetPendingMigrationsAsync());
        Assert.Empty(pending);

        // Fails if a model change was made without adding a migration.
        Assert.False(await api.Db(db => Task.FromResult(db.Database.HasPendingModelChanges())));
    }

    [Fact]
    public async Task Swagger_and_metrics_are_served()
    {
        using var client = api.CreateAnonymousClient();

        await client.GetAsync("/swagger/v1/swagger.json").Expect(HttpStatusCode.OK);
        await client.GetAsync("/metrics").Expect(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("GET", "/api/products/admin")]
    [InlineData("GET", "/api/stock/remaining")]
    [InlineData("GET", "/api/finance/summary")]
    [InlineData("GET", "/api/expenses")]
    [InlineData("GET", "/api/orders")]
    [InlineData("GET", "/api/orders/dashboard/last-month")]
    [InlineData("GET", "/api/inventoryanalytics/matrix")]
    [InlineData("GET", "/api/users")]
    [InlineData("GET", "/api/roles")]
    [InlineData("GET", "/api/websitevisits/monthly")]
    [InlineData("GET", "/api/sms/cost")]
    [InlineData("PUT", "/api/brands/1/discount")]
    [InlineData("DELETE", "/api/products/1")]
    public async Task Admin_endpoints_reject_anonymous_callers(string method, string url)
    {
        using var client = api.CreateAnonymousClient();

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Forged_token_is_rejected()
    {
        using var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer",
            "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ4In0.c2lnbmF0dXJl");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/orders")).StatusCode);
    }
}
