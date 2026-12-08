using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PharmacyAPI.Services;
using PharmacyAPI.Tests.Infrastructure;

namespace PharmacyAPI.Tests.Api;

[Collection(ApiCollection.Name)]
public class FinanceTests(ApiFactory api)
{
    private readonly TestData _data = new(api);
    private readonly HttpClient _admin = api.CreateAdminClient();

    private BusinessClock Clock => api.Services.GetRequiredService<BusinessClock>();

    private async Task<JsonElement> Get(string url) =>
        await (await _admin.GetAsync(url).Expect(HttpStatusCode.OK)).ReadJson();

    private Task MoveOrder(int orderId, DateTime utc) =>
        api.Db(db => db.Orders.Where(o => o.Id == orderId)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.OrderDate, utc)));

    // =====================================================
    // EXPENSES
    // =====================================================

    [Fact]
    public async Task Expense_crud()
    {
        var category = TestData.Unique("rent");

        var created = await (await _admin.PostAsJsonAsync("/api/expenses", new
        {
            amount = 1500.555m,
            category = "  " + category + "  ",
            description = "  إيجار المحل  ",
            expenseDate = "2026-11-15"
        }).Expect(HttpStatusCode.Created)).ReadJson();

        var id = created.Int("id");
        Assert.Equal(1500.56m, created.Dec("amount"));          // rounded
        Assert.Equal(category, created.Str("category"));        // trimmed
        Assert.Equal("إيجار المحل", created.Str("description"));
        // 15 Nov 00:00 Cairo (UTC+2) = 14 Nov 22:00 UTC
        Assert.Equal(new DateTime(2026, 11, 14, 22, 0, 0), created.GetProperty("expenseDate").GetDateTime());

        var updated = await (await _admin.PutAsJsonAsync($"/api/expenses/{id}", new
        {
            amount = 1200,
            category,
            description = (string?)null
        }).Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(1200m, updated.Dec("amount"));
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("description").ValueKind);

        await _admin.GetAsync($"/api/expenses/{id}").Expect(HttpStatusCode.OK);
        await _admin.DeleteAsync($"/api/expenses/{id}").Expect(HttpStatusCode.OK);
        await _admin.DeleteAsync($"/api/expenses/{id}").Expect(HttpStatusCode.NotFound);
        await _admin.GetAsync($"/api/expenses/{id}").Expect(HttpStatusCode.NotFound);
        await _admin.PutAsJsonAsync($"/api/expenses/{id}", new { amount = 1, category = "x" }).Expect(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(0, "x")]
    [InlineData(-10, "x")]
    [InlineData(10, "")]
    [InlineData(10, "   ")]
    public async Task Expense_validation(decimal amount, string category)
    {
        await _admin.PostAsJsonAsync("/api/expenses", new { amount, category }).Expect(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Expense_text_length_limits()
    {
        await _admin.PostAsJsonAsync("/api/expenses", new { amount = 1, category = new string('x', 101) })
            .Expect(HttpStatusCode.BadRequest);
        await _admin.PostAsJsonAsync("/api/expenses", new { amount = 1, category = "x", description = new string('x', 501) })
            .Expect(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Expense_on_the_summer_time_change_day_is_accepted()
    {
        var body = await (await _admin.PostAsJsonAsync("/api/expenses", new
        {
            amount = 10,
            category = TestData.Unique("dst"),
            expenseDate = "2027-04-30"
        }).Expect(HttpStatusCode.Created)).ReadJson();

        Assert.Equal(new DateTime(2027, 4, 29, 22, 0, 0), body.GetProperty("expenseDate").GetDateTime());
    }

    [Fact]
    public async Task Expense_filters_summary_and_categories()
    {
        var rent = TestData.Unique("rent");
        var ads = TestData.Unique("ads");

        // A month nobody else uses.
        foreach (var (amount, category, date) in new[]
        {
            (300m, rent, "2023-03-01"),
            (100m, rent, "2023-03-31"),   // "to" is inclusive: the whole day counts
            (100m, ads, "2023-03-15"),
            (999m, ads, "2023-04-01")     // outside the range
        })
        {
            await _admin.PostAsJsonAsync("/api/expenses", new { amount, category, expenseDate = date })
                .Expect(HttpStatusCode.Created);
        }

        var list = await Get("/api/expenses?from=2023-03-01&to=2023-03-31");
        Assert.Equal(3, list.Int("totalCount"));

        var rentOnly = await Get($"/api/expenses?from=2023-03-01&to=2023-03-31&category={rent}");
        Assert.Equal(2, rentOnly.Int("totalCount"));
        Assert.All(rentOnly.GetProperty("items").EnumerateArray(), e => Assert.Equal(rent, e.Str("category")));

        var paged = await Get("/api/expenses?from=2023-03-01&to=2023-03-31&pageSize=2&page=2");
        Assert.Single(paged.GetProperty("items").EnumerateArray());
        Assert.Equal(2, paged.Int("totalPages"));
        Assert.False(paged.Bool("hasMore"));

        var summary = await Get("/api/expenses/summary?from=2023-03-01&to=2023-03-31");
        Assert.Equal(500m, summary.Dec("total"));
        Assert.Equal(3, summary.Int("count"));

        var byCategory = summary.GetProperty("byCategory").EnumerateArray().ToList();
        Assert.Equal(rent, byCategory[0].Str("category"));     // largest first
        Assert.Equal(400m, byCategory[0].Dec("total"));
        Assert.Equal(80m, byCategory[0].Dec("percentage"));
        Assert.Equal(20m, byCategory[1].Dec("percentage"));

        var categories = (await Get("/api/expenses/categories")).EnumerateArray().Select(c => c.GetString()).ToList();
        Assert.Contains(rent, categories);
        Assert.Contains(ads, categories);
        Assert.Equal(categories.Distinct().Count(), categories.Count);
    }

    [Fact]
    public async Task Arabic_text_round_trips()
    {
        var category = "مرتبات " + Guid.NewGuid().ToString("N")[..6];

        var created = await (await _admin.PostAsJsonAsync("/api/expenses", new
        {
            amount = 75,
            category,
            description = "تجربة عربي ١٢٣"
        }).Expect(HttpStatusCode.Created)).ReadJson();

        var fetched = await Get($"/api/expenses/{created.Int("id")}");
        Assert.Equal(category, fetched.Str("category"));
        Assert.Equal("تجربة عربي ١٢٣", fetched.Str("description"));
    }

    // =====================================================
    // CASH MOVEMENTS
    // =====================================================

    [Fact]
    public async Task Cash_movement_validation_and_delete()
    {
        await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = "Deposit", amount = 0 }).Expect(HttpStatusCode.BadRequest);
        await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = "Deposit", amount = -5 }).Expect(HttpStatusCode.BadRequest);
        await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = "Withdrawal", amount = -5 }).Expect(HttpStatusCode.BadRequest);
        await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = "Gift", amount = 5 }).Expect(HttpStatusCode.BadRequest);
        await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = 99, amount = 5 }).Expect(HttpStatusCode.BadRequest);
        await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = "Deposit", amount = 5, notes = new string('x', 501) })
            .Expect(HttpStatusCode.BadRequest);

        // Numbers work too (2 = Withdrawal), stored as a negative amount.
        var withdrawal = await (await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = 2, amount = 40 })
            .Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal("Withdrawal", withdrawal.Str("type"));
        Assert.Equal(-40m, withdrawal.Dec("amount"));

        var adjustment = await (await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = "Adjustment", amount = -12.5m, notes = "جرد" })
            .Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(-12.5m, adjustment.Dec("amount"));

        var list = await Get("/api/finance/cash-movements?pageSize=100");
        Assert.Contains(list.GetProperty("items").EnumerateArray(), m => m.Int("id") == adjustment.Int("id"));

        await _admin.DeleteAsync($"/api/finance/cash-movements/{withdrawal.Int("id")}").Expect(HttpStatusCode.OK);
        await _admin.DeleteAsync($"/api/finance/cash-movements/{adjustment.Int("id")}").Expect(HttpStatusCode.OK);
        await _admin.DeleteAsync($"/api/finance/cash-movements/{adjustment.Int("id")}").Expect(HttpStatusCode.NotFound);
    }

    // =====================================================
    // SUMMARY: CASH, RECEIVABLES, INVENTORY
    // =====================================================

    [Fact]
    public async Task Summary_tracks_every_cash_source_exactly()
    {
        var before = await Get("/api/finance/summary");

        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 100, cost: 60);

        await _data.Receive(id, 10, unitCost: 60);                      // -600 cash
        var opening = await _data.Receive(id, 5, unitCost: 60, paidFromCash: false); // no cash effect

        await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = "Deposit", amount = 1000 }).Expect(HttpStatusCode.OK);
        await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = "Withdrawal", amount = 200 }).Expect(HttpStatusCode.OK);
        await _admin.PostAsJsonAsync("/api/finance/cash-movements", new { type = "Adjustment", amount = -50 }).Expect(HttpStatusCode.OK);
        await _admin.PostAsJsonAsync("/api/expenses", new { amount = 150, category = "x" }).Expect(HttpStatusCode.Created);

        var confirmed = await _data.Order(200, (id, 2));
        await _data.SetStatus(confirmed, "Confirmed");                   // +200 collected
        await _data.Order(100, (id, 1));                                 // +100 pending
        var cancelled = await _data.Order(100, (id, 1));
        await _admin.PutAsync($"/api/orders/{cancelled}/cancel", null).Expect(HttpStatusCode.OK); // nothing

        var after = await Get("/api/finance/summary");

        decimal Delta(params string[] path)
        {
            JsonElement a = after, b = before;
            foreach (var p in path) { a = a.GetProperty(p); b = b.GetProperty(p); }
            return a.GetDecimal() - b.GetDecimal();
        }

        Assert.Equal(1000m, Delta("cash", "deposits"));
        Assert.Equal(200m, Delta("cash", "withdrawals"));
        Assert.Equal(-50m, Delta("cash", "adjustments"));
        Assert.Equal(200m, Delta("cash", "collectedSales"));
        Assert.Equal(1m, Delta("cash", "collectedOrders"));
        Assert.Equal(600m, Delta("cash", "stockPurchases"));
        Assert.Equal(150m, Delta("cash", "expenses"));

        // 1000 - 200 - 50 + 200 - 600 - 150
        Assert.Equal(200m, Delta("cashOnHand"));

        Assert.Equal(100m, Delta("pendingCollection", "amount"));
        Assert.Equal(1m, Delta("pendingCollection", "orders"));

        // 15 received - 3 sold (cancelled doesn't count) = 12 pieces
        Assert.Equal(12m, Delta("inventory", "units"));
        Assert.Equal(720m, Delta("inventory", "valueAtCost"));
        Assert.Equal(1200m, Delta("inventory", "valueAtSellingPrice"));
        Assert.Equal(480m, Delta("inventory", "expectedProfit"));

        Assert.Equal(200m + 100m + 720m, Delta("totalAssets"));

        Assert.Equal(["Confirmed", "Processing", "Shipped", "Delivered"],
            after.GetProperty("collectedStatuses").EnumerateArray().Select(s => s.GetString()));

        // Moving a confirmed order further along doesn't count it twice.
        await _data.SetStatus(confirmed, "Delivered");
        var afterDelivery = await Get("/api/finance/summary");
        Assert.Equal(after.Dec("cashOnHand"), afterDelivery.Dec("cashOnHand"));

        // Marking the opening receipt as paid from cash takes its cost out of the cash.
        await _admin.PutAsJsonAsync($"/api/stock/transactions/{opening}/paid-from-cash", true).Expect(HttpStatusCode.OK);
        var afterToggle = await Get("/api/finance/summary");
        Assert.Equal(300m, afterToggle.GetProperty("cash").Dec("stockPurchases") - after.GetProperty("cash").Dec("stockPurchases"));
        Assert.Equal(-300m, afterToggle.Dec("cashOnHand") - after.Dec("cashOnHand"));

        await _admin.PutAsJsonAsync("/api/stock/transactions/999999/paid-from-cash", true).Expect(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Inventory_value_lists_products_by_value_and_counts_oversold_separately()
    {
        var brandId = await _data.Brand();
        var cheap = await _data.Product(brandId, price: 20, cost: 10);
        var dear = await _data.Product(brandId, price: 500, cost: 300, discount: 10);
        var oversold = await _data.Product(brandId, price: 10, cost: 5, alwaysAvailable: true);

        await _data.Receive(cheap, 4);
        await _data.Receive(dear, 2);
        await _data.Order(20, (oversold, 2));

        var value = await Get("/api/finance/inventory-value");
        var rows = value.GetProperty("products").EnumerateArray().ToList();

        var dearRow = rows.Single(r => r.Int("productId") == dear);
        Assert.Equal(2, dearRow.Int("remaining"));
        Assert.Equal(600m, dearRow.Dec("valueAtCost"));
        Assert.Equal(500m, dearRow.Dec("listPrice"));
        Assert.Equal(450m, dearRow.Dec("sellingPrice"));
        Assert.Equal(900m, dearRow.Dec("valueAtSellingPrice"));

        Assert.True(rows.FindIndex(r => r.Int("productId") == dear) < rows.FindIndex(r => r.Int("productId") == cheap));
        Assert.DoesNotContain(rows, r => r.Int("productId") == oversold);

        var totals = value.GetProperty("totals");
        Assert.True(totals.Int("oversoldProducts") >= 1);
        Assert.True(totals.Int("oversoldUnits") >= 2);
        Assert.Equal(100m, Math.Round(rows.Sum(r => r.Dec("percentage")), 0));
    }

    // =====================================================
    // MONTHLY P&L
    // =====================================================

    [Fact]
    public async Task Monthly_report_compare_and_history_are_exact()
    {
        // Two old months that no other test touches.
        var (y, m) = Clock.RelativeMonth(-30);
        var (py, pm) = Clock.RelativeMonth(-31);
        var (start, _) = Clock.MonthRange(y, m);
        var (prevStart, _) = Clock.MonthRange(py, pm);

        var brandId = await _data.Brand();
        var serum = await _data.Product(brandId, price: 100, cost: 60, name: TestData.Unique("serum"));
        var cream = await _data.Product(brandId, price: 50, cost: 20, name: TestData.Unique("cream"));
        await _data.Receive(serum, 50);
        await _data.Receive(cream, 50);

        // Current month: 2 confirmed orders = 3 serums (300) + 2 creams (100);
        // 1 cancelled order and 1 pending order (not revenue yet).
        var o1 = await _data.Order(300, (serum, 3));
        var o2 = await _data.Order(100, (cream, 2));
        var o3 = await _data.Order(100, (serum, 1));
        var o4 = await _data.Order(100, (serum, 1));
        await _data.SetStatus(o1, "Confirmed");
        await _data.SetStatus(o2, "Shipped");
        await _admin.PutAsync($"/api/orders/{o3}/cancel", null).Expect(HttpStatusCode.OK);
        foreach (var o in new[] { o1, o2, o3, o4 })
            await MoveOrder(o, start.AddDays(10));

        // Previous month: 1 serum (100).
        var p1 = await _data.Order(100, (serum, 1));
        await _data.SetStatus(p1, "Delivered");
        await MoveOrder(p1, prevStart.AddDays(5));

        // A stock purchase in the current month: 10 x 60.
        var receipt = await _data.Receive(serum, 10, unitCost: 60);
        await api.Db(db => db.StockTransactions.Where(t => t.Id == receipt)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.TransactionDate, start.AddDays(2))));

        var rent = TestData.Unique("rent");
        var ads = TestData.Unique("ads");
        string LocalDate(DateTime utcStart, int days) =>
            TimeZoneInfo.ConvertTimeFromUtc(utcStart, Clock.TimeZone).AddDays(days).ToString("yyyy-MM-dd");

        await _admin.PostAsJsonAsync("/api/expenses", new { amount = 120, category = rent, expenseDate = LocalDate(start, 3) }).Expect(HttpStatusCode.Created);
        await _admin.PostAsJsonAsync("/api/expenses", new { amount = 30, category = ads, expenseDate = LocalDate(start, 4) }).Expect(HttpStatusCode.Created);
        await _admin.PostAsJsonAsync("/api/expenses", new { amount = 10, category = rent, expenseDate = LocalDate(prevStart, 1) }).Expect(HttpStatusCode.Created);

        var report = await Get($"/api/finance/monthly?year={y}&month={m}");

        Assert.Equal(2, report.Int("orders"));
        Assert.Equal(1, report.Int("cancelledOrders"));
        Assert.Equal(5, report.Int("unitsSold"));
        Assert.Equal(400m, report.Dec("sales"));
        Assert.Equal(220m, report.Dec("costOfGoods"));      // 3x60 + 2x20
        Assert.Equal(180m, report.Dec("grossProfit"));
        Assert.Equal(150m, report.Dec("expenses"));
        Assert.Equal(30m, report.Dec("netProfit"));
        Assert.Equal(7.5m, report.Dec("netMargin"));
        Assert.Equal(200m, report.Dec("averageOrderValue"));
        Assert.Equal(600m, report.Dec("stockPurchases"));

        var byCategory = report.GetProperty("expensesByCategory").EnumerateArray().ToList();
        Assert.Equal(rent, byCategory[0].Str("category"));
        Assert.Equal(80m, byCategory[0].Dec("percentage"));

        var top = report.GetProperty("topProducts").EnumerateArray().ToList();
        Assert.Equal(serum, top[0].Int("productId"));
        Assert.Equal(3, top[0].Int("quantity"));
        Assert.Equal(300m, top[0].Dec("sales"));
        Assert.Equal(120m, top[0].Dec("profit"));
        Assert.Equal(cream, top[1].Int("productId"));

        // Previous month: sales 100, gross 40, expenses 10, net 30.
        var compare = await Get($"/api/finance/monthly/compare?year={y}&month={m}");
        Assert.Equal(pm, compare.GetProperty("previous").Int("month"));
        Assert.Equal(100m, compare.GetProperty("previous").Dec("sales"));

        var change = compare.GetProperty("changePercent");
        Assert.Equal(300m, change.Dec("sales"));            // 100 -> 400
        Assert.Equal(100m, change.Dec("orders"));           // 1 -> 2
        Assert.Equal(350m, change.Dec("grossProfit"));      // 40 -> 180
        Assert.Equal(1400m, change.Dec("expenses"));        // 10 -> 150
        Assert.Equal(0m, change.Dec("netProfit"));          // 30 -> 30

        // History covers the same month with the same numbers (oldest first).
        var history = (await Get("/api/finance/monthly/history?months=36")).EnumerateArray().ToList();
        Assert.Equal(36, history.Count);
        var fromHistory = history.Single(h => h.Int("year") == y && h.Int("month") == m);
        Assert.Equal(400m, fromHistory.Dec("sales"));
        Assert.Equal(30m, fromHistory.Dec("netProfit"));
        Assert.True(history.First().Int("year") * 12 + history.First().Int("month")
                  < history.Last().Int("year") * 12 + history.Last().Int("month"));

        Assert.Equal(36, (await Get("/api/finance/monthly/history?months=500")).GetArrayLength());
        Assert.Equal(1, (await Get("/api/finance/monthly/history?months=0")).GetArrayLength());
    }

    [Fact]
    public async Task Monthly_endpoints_default_to_this_month_and_last_month()
    {
        var (y, m) = Clock.RelativeMonth(0);
        var (ly, lm) = Clock.RelativeMonth(-1);

        var report = await Get("/api/finance/monthly");
        Assert.Equal((y, m), (report.Int("year"), report.Int("month")));

        var compare = await Get("/api/finance/monthly/compare");
        Assert.Equal((ly, lm), (compare.GetProperty("current").Int("year"), compare.GetProperty("current").Int("month")));

        await _admin.GetAsync("/api/finance/monthly?year=2026&month=13").Expect(HttpStatusCode.BadRequest);
        await _admin.GetAsync("/api/finance/monthly?year=1990&month=1").Expect(HttpStatusCode.BadRequest);
        await _admin.GetAsync("/api/finance/monthly/compare?year=2026&month=0").Expect(HttpStatusCode.BadRequest);
    }

    // =====================================================
    // DASHBOARD
    // =====================================================

    [Fact]
    public async Task Dashboard_current_last_and_total()
    {
        var current0 = await Get("/api/orders/dashboard/current-month");
        var last0 = await Get("/api/orders/dashboard/last-month");
        var total0 = await Get("/api/orders/dashboard/total");

        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 100, cost: 70);
        await _data.Receive(id, 10);

        await _data.Order(200, (id, 2));                       // this month
        var lastMonthOrder = await _data.Order(100, (id, 1));  // moved to last month
        var (ly, lm) = Clock.RelativeMonth(-1);
        var (lastStart, _) = Clock.MonthRange(ly, lm);
        await MoveOrder(lastMonthOrder, lastStart.AddDays(3));

        var localLast = TimeZoneInfo.ConvertTimeFromUtc(lastStart, Clock.TimeZone).AddDays(5).ToString("yyyy-MM-dd");
        await _admin.PostAsJsonAsync("/api/expenses", new { amount = 25, category = "x", expenseDate = localLast }).Expect(HttpStatusCode.Created);
        await _admin.PostAsJsonAsync("/api/expenses", new { amount = 15, category = "x" }).Expect(HttpStatusCode.Created);

        var current = await Get("/api/orders/dashboard/current-month");
        var last = await Get("/api/orders/dashboard/last-month");
        var total = await Get("/api/orders/dashboard/total");

        Assert.Equal(lm, last.Int("month"));
        Assert.Equal(JsonValueKind.Null, total.GetProperty("month").ValueKind);

        Assert.Equal(1, current.Int("orders") - current0.Int("orders"));
        Assert.Equal(200m, current.Dec("sales") - current0.Dec("sales"));
        Assert.Equal(60m, current.Dec("gain") - current0.Dec("gain"));
        Assert.Equal(15m, current.Dec("expenses") - current0.Dec("expenses"));
        Assert.Equal(45m, current.Dec("netProfit") - current0.Dec("netProfit"));

        Assert.Equal(1, last.Int("orders") - last0.Int("orders"));
        Assert.Equal(100m, last.Dec("sales") - last0.Dec("sales"));
        Assert.Equal(30m, last.Dec("gain") - last0.Dec("gain"));
        Assert.Equal(25m, last.Dec("expenses") - last0.Dec("expenses"));

        Assert.Equal(2, total.Int("orders") - total0.Int("orders"));
        Assert.Equal(300m, total.Dec("sales") - total0.Dec("sales"));
        Assert.Equal(40m, total.Dec("expenses") - total0.Dec("expenses"));

        if (current.Int("orders") > 0)
            Assert.Equal(Math.Round(current.Dec("sales") / current.Int("orders"), 2), current.Dec("averageOrderValue"));
    }

    // =====================================================
    // BRAND DISCOUNT
    // =====================================================

    [Fact]
    public async Task Brand_discount_is_all_or_nothing_and_restores_previous_discounts()
    {
        var brandId = await _data.Brand();
        var otherBrand = await _data.Brand();
        var p1 = await _data.Product(brandId, price: 100, cost: 60, discount: 5);
        var p2 = await _data.Product(brandId, price: 200, cost: 150);
        var deleted = await _data.Product(brandId, price: 100, cost: 99);
        var other = await _data.Product(otherBrand, price: 100, cost: 10, discount: 7);
        await _admin.DeleteAsync($"/api/products/{deleted}").Expect(HttpStatusCode.NoContent);

        Task<decimal> Discount(int id) => api.Db(db => db.Products.Where(p => p.Id == id).Select(p => p.DiscountPercentage).SingleAsync());

        var check = await Get($"/api/brands/{brandId}/discount/check?percentage=30");
        Assert.False(check.Bool("applied"));
        Assert.Equal(2, check.Int("productsCount"));          // deleted product ignored
        Assert.Equal(25m, check.Dec("maxDiscountWithoutLoss"));
        var loss = check.GetProperty("lossProducts").EnumerateArray().Single();
        Assert.Equal(p2, loss.Int("productId"));
        Assert.Equal(140m, loss.Dec("priceAfterDiscount"));
        Assert.Equal(10m, loss.Dec("lossPerUnit"));

        // Rejected: nothing changes.
        var rejected = await (await _admin.PutAsJsonAsync($"/api/brands/{brandId}/discount", new { percentage = 30 })
            .Expect(HttpStatusCode.BadRequest)).ReadJson();
        Assert.False(rejected.Bool("applied"));
        Assert.Equal(5m, await Discount(p1));
        Assert.Equal(0m, await Discount(p2));

        // Exactly at cost is allowed.
        await _admin.PutAsJsonAsync($"/api/brands/{brandId}/discount", new { percentage = 25 }).Expect(HttpStatusCode.OK);
        Assert.Equal(25m, await Discount(p1));
        Assert.Equal(25m, await Discount(p2));
        Assert.Equal(7m, await Discount(other));

        var brand = await Get($"/api/brands/{brandId}");
        Assert.Equal(25m, brand.Dec("discountPercentage"));

        // Orders are priced with the brand discount.
        await _data.Receive(p2, 2);
        await _data.Order(150, (p2, 1));

        // Changing the brand discount keeps the original discounts for later.
        await _admin.PutAsJsonAsync($"/api/brands/{brandId}/discount", new { percentage = 20 }).Expect(HttpStatusCode.OK);

        // A discount edited by hand leaves the brand discount.
        await _admin.PutAsync($"/api/products/{p2}/remove-discount", null).Expect(HttpStatusCode.OK);

        var removed = await (await _admin.DeleteAsync($"/api/brands/{brandId}/discount").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(1, removed.Int("productsRestored"));
        Assert.Equal(5m, await Discount(p1));
        Assert.Equal(0m, await Discount(p2));
        Assert.Equal(0m, (await Get($"/api/brands/{brandId}")).Dec("discountPercentage"));
    }

    [Fact]
    public async Task Brand_discount_validation()
    {
        var brandId = await _data.Brand();
        var empty = await _data.Brand();
        await _data.Product(brandId);

        foreach (var pct in new[] { 0m, -5m, 100.01m })
            await _admin.PutAsJsonAsync($"/api/brands/{brandId}/discount", new { percentage = pct }).Expect(HttpStatusCode.BadRequest);

        await _admin.PutAsJsonAsync($"/api/brands/{empty}/discount", new { percentage = 10 }).Expect(HttpStatusCode.BadRequest);
        await _admin.PutAsJsonAsync("/api/brands/999999/discount", new { percentage = 10 }).Expect(HttpStatusCode.NotFound);
        await _admin.GetAsync("/api/brands/999999/discount/check?percentage=10").Expect(HttpStatusCode.NotFound);
        await _admin.DeleteAsync("/api/brands/999999/discount").Expect(HttpStatusCode.NotFound);

        // Removing when there is no brand discount is harmless.
        var removed = await (await _admin.DeleteAsync($"/api/brands/{brandId}/discount").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(0, removed.Int("productsRestored"));
    }
}
