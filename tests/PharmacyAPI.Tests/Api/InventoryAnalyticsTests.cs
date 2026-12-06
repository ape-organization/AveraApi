using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Data;
using PharmacyAPI.Models;
using PharmacyAPI.Tests.Infrastructure;

namespace PharmacyAPI.Tests.Api;

[Collection(ApiCollection.Name)]
public class InventoryAnalyticsTests(ApiFactory api)
{
    private readonly TestData _data = new(api);
    private readonly HttpClient _admin = api.CreateAdminClient();

    private async Task<JsonElement> Get(string url) =>
        await (await _admin.GetAsync(url).Expect(HttpStatusCode.OK)).ReadJson();

    /// <summary>
    /// Writes past sales straight into the database: one delivered order
    /// per entry, <c>daysAgo</c> days back.
    /// </summary>
    private Task History(int productId, decimal price, decimal cost, params (int DaysAgo, int Quantity)[] sales) =>
        api.Db(async db =>
        {
            var client = new Client { Name = "history", PhoneNumber = TestData.NewPhone(), CreatedAt = DateTime.UtcNow };
            db.Clients.Add(client);

            foreach (var (daysAgo, quantity) in sales)
            {
                db.Orders.Add(new Order
                {
                    Client = client,
                    OrderDate = DateTime.UtcNow.AddDays(-daysAgo),
                    Status = OrderStatus.Delivered,
                    TotalAmount = price * quantity,
                    Items = [new OrderItem { ProductId = productId, Quantity = quantity, UnitPrice = price, ActualPrice = cost }]
                });
            }

            await db.SaveChangesAsync();
        });

    private Task Backdate(int productId, int daysAgo) =>
        api.Db(async db =>
        {
            var date = DateTime.UtcNow.AddDays(-daysAgo);
            await db.Products.Where(p => p.Id == productId).ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, date));
            await db.StockTransactions.Where(t => t.Items.Any(i => i.ProductId == productId))
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.TransactionDate, date));
        });

    [Fact]
    public async Task Steady_seller_is_AX_forecast_with_SES_and_flagged_for_reorder()
    {
        var brandId = await _data.Brand();
        // Very high price so it is the top revenue product (A) in the database.
        var id = await _data.Product(brandId, price: 100_000, cost: 50_000);
        await _data.Receive(id, 110);
        // 68 days = 10 full weeks of history, one sale in each week.
        await Backdate(id, 68);

        int[] weekly = [10, 11, 9, 10, 12, 10, 9, 11, 10, 10];
        await History(id, 100_000, 50_000, weekly.Select((q, i) => (DaysAgo: 3 + 7 * i, Quantity: q)).ToArray());

        var item = (await Get("/api/inventoryanalytics/classification?class=AX"))
            .GetProperty("items").EnumerateArray().Single(p => p.Int("productId") == id);

        Assert.Equal("A", item.Str("abc"));
        Assert.Equal("X", item.Str("xyz"));
        Assert.Equal("Stable", item.Str("demandPattern"));
        Assert.Equal(102, item.Int("quantitySold"));
        Assert.Equal(8, item.Int("remaining"));
        Assert.True(item.GetProperty("coefficientOfVariation").GetDouble() < 0.5);

        var forecast = await Get($"/api/inventoryanalytics/forecast/{id}?horizon=3");
        Assert.Equal("SES", forecast.Str("method"));
        Assert.InRange(forecast.GetProperty("forecastPerPeriod").GetDouble(), 9, 11.5);
        Assert.Equal(3, forecast.GetProperty("forecast").GetArrayLength());
        Assert.Equal(0.95, forecast.GetProperty("serviceLevel").GetDouble());
        Assert.True(forecast.Bool("needsReorder"));          // 8 left, ~10 a week, 1 week lead time
        Assert.True(forecast.Int("suggestedOrderQuantity") > 20);

        var reorder = await Get("/api/inventoryanalytics/reorder");
        Assert.Contains(reorder.EnumerateArray(), p => p.Int("productId") == id);
    }

    [Fact]
    public async Task Intermittent_seller_is_Z_and_forecast_with_Croston()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(id, 100);
        await Backdate(id, 80);

        await History(id, 10, 5, (5, 8), (40, 1), (75, 6));

        var item = (await Get("/api/inventoryanalytics/classification"))
            .GetProperty("items").EnumerateArray().Single(p => p.Int("productId") == id);

        Assert.Equal("Z", item.Str("xyz"));
        Assert.Equal("Erratic", item.Str("demandPattern"));

        var forecast = await Get($"/api/inventoryanalytics/forecast/{id}");
        Assert.Equal("Croston", forecast.Str("method"));
        Assert.True(forecast.GetProperty("forecastPerPeriod").GetDouble() > 0);
    }

    [Fact]
    public async Task New_product_has_insufficient_history_and_unsold_product_has_no_demand()
    {
        var brandId = await _data.Brand();
        var fresh = await _data.Product(brandId, price: 10, cost: 5);
        var unsold = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(fresh, 10);
        await _data.Order(10, (fresh, 1));

        var items = (await Get("/api/inventoryanalytics/classification")).GetProperty("items").EnumerateArray().ToList();

        var f = items.Single(p => p.Int("productId") == fresh);
        Assert.Equal("InsufficientHistory", f.Str("demandPattern"));
        Assert.EndsWith("-", f.Str("class"));

        var u = items.Single(p => p.Int("productId") == unsold);
        Assert.Equal("NoDemand", u.Str("demandPattern"));
        Assert.Equal("C-", u.Str("class"));

        var forecast = await Get($"/api/inventoryanalytics/forecast/{unsold}");
        Assert.Equal("None", forecast.Str("method"));
        Assert.False(forecast.Bool("needsReorder"));
    }

    [Fact]
    public async Task Slow_moving_suggests_a_discount_that_never_sells_below_cost()
    {
        var brandId = await _data.Brand();
        var idle = await _data.Product(brandId, price: 100, cost: 90);   // max 10% without loss
        var idleCheap = await _data.Product(brandId, price: 100, cost: 20);
        await _data.Receive(idle, 20);
        await _data.Receive(idleCheap, 5);
        await Backdate(idle, 60);
        await Backdate(idleCheap, 60);

        var slow = (await Get("/api/inventoryanalytics/slow-moving")).EnumerateArray().ToList();

        var a = slow.Single(p => p.Int("productId") == idle);
        Assert.Equal("NeverSold", a.Str("reason"));
        Assert.Equal(10m, a.Dec("maxDiscountWithoutLoss"));
        Assert.Equal(10m, a.Dec("suggestedDiscountPercentage"));
        Assert.Equal(1800m, a.Dec("stockValueAtCost"));
        Assert.InRange(a.Int("daysIdle"), 59, 61);

        var b = slow.Single(p => p.Int("productId") == idleCheap);
        Assert.Equal(25m, b.Dec("suggestedDiscountPercentage"));

        // Sorted by money tied up.
        Assert.True(slow.FindIndex(p => p.Int("productId") == idle) < slow.FindIndex(p => p.Int("productId") == idleCheap));

        // With a longer threshold they're not idle yet.
        var strict = (await Get("/api/inventoryanalytics/slow-moving?idleDays=90")).EnumerateArray();
        Assert.DoesNotContain(strict, p => p.Int("productId") == idle && p.Str("reason") == "NeverSold");
    }

    [Fact]
    public async Task Matrix_and_bases_and_not_found()
    {
        var matrix = await Get("/api/inventoryanalytics/matrix");
        var cells = matrix.GetProperty("cells").EnumerateArray().ToList();

        Assert.Equal(12, cells.Count);
        Assert.Equal(
            ["AX", "AY", "AZ", "A-", "BX", "BY", "BZ", "B-", "CX", "CY", "CZ", "C-"],
            cells.Select(c => c.Str("class")));
        Assert.InRange(cells.Sum(c => c.GetProperty("shareOfRevenue").GetDouble()), 0.999, 1.001);

        await _admin.GetAsync("/api/inventoryanalytics/classification?basis=Profit").Expect(HttpStatusCode.OK);
        await _admin.GetAsync("/api/inventoryanalytics/classification?basis=Quantity&class=A").Expect(HttpStatusCode.OK);
        await _admin.GetAsync("/api/inventoryanalytics/matrix?basis=Profit").Expect(HttpStatusCode.OK);

        await _admin.GetAsync("/api/inventoryanalytics/forecast/999999").Expect(HttpStatusCode.NotFound);

        var brandId = await _data.Brand();
        var id = await _data.Product(brandId);
        var longForecast = await Get($"/api/inventoryanalytics/forecast/{id}?horizon=500");
        Assert.Equal(26, longForecast.GetProperty("forecast").GetArrayLength());
    }
}
