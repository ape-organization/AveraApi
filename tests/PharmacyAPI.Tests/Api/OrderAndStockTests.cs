using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Tests.Infrastructure;

namespace PharmacyAPI.Tests.Api;

[Collection(ApiCollection.Name)]
public class OrderAndStockTests(ApiFactory api)
{
    private readonly TestData _data = new(api);
    private readonly HttpClient _admin = api.CreateAdminClient();

    // =====================================================
    // STOCK RECEIPTS
    // =====================================================

    [Fact]
    public async Task Receiving_stock_merges_duplicate_lines_and_reports_cost()
    {
        var brandId = await _data.Brand();
        var a = await _data.Product(brandId, price: 100, cost: 40);
        var b = await _data.Product(brandId, price: 100, cost: 30);

        var receipt = await (await _admin.PostAsJsonAsync("/api/stock/transactions", new
        {
            supplierName = "  المورد  ",
            notes = "",
            items = new object[]
            {
                new { productId = a, quantity = 2, unitCost = 35m },
                new { productId = a, quantity = 3, unitCost = 38m },   // merged, last cost wins
                new { productId = b, quantity = 4, unitCost = (decimal?)null } // product cost used
            }
        }).Expect(HttpStatusCode.Created)).ReadJson();

        Assert.Equal("المورد", receipt.Str("supplierName"));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, receipt.GetProperty("notes").ValueKind);
        Assert.True(receipt.Bool("paidFromCash"));

        var lines = receipt.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, lines.Count);
        Assert.Equal(5, lines.Single(l => l.Int("productId") == a).Int("quantity"));
        Assert.Equal(38m, lines.Single(l => l.Int("productId") == a).Dec("unitCost"));

        // 5 x 38 + 4 x 30 (product cost)
        Assert.Equal(310m, receipt.Dec("totalCost"));

        Assert.Equal(5, await _data.Remaining(a));
        Assert.Equal(4, await _data.Remaining(b));

        var id = receipt.Int("id");
        var fetched = await (await _admin.GetAsync($"/api/stock/transactions/{id}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(310m, fetched.Dec("totalCost"));
        await _admin.GetAsync("/api/stock/transactions/999999").Expect(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Receiving_stock_validation()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId);

        await _admin.PostAsJsonAsync("/api/stock/transactions", new { items = Array.Empty<object>() })
            .Expect(HttpStatusCode.BadRequest);
        await _admin.PostAsJsonAsync("/api/stock/transactions", new { items = new[] { new { productId = id, quantity = 0 } } })
            .Expect(HttpStatusCode.BadRequest);
        await _admin.PostAsJsonAsync("/api/stock/transactions", new { items = new[] { new { productId = id, quantity = 1, unitCost = -1m } } })
            .Expect(HttpStatusCode.BadRequest);
        await _admin.PostAsJsonAsync("/api/stock/transactions", new { items = new[] { new { productId = 999999, quantity = 1 } } })
            .Expect(HttpStatusCode.NotFound);

        // Nothing was recorded by the failed attempts.
        Assert.Equal(0, await _data.Remaining(id));
    }

    [Fact]
    public async Task Transactions_are_paged_newest_first()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId);
        var first = await _data.Receive(id, 1);
        var second = await _data.Receive(id, 1);

        var page = await (await _admin.GetAsync("/api/stock/transactions?page=1&pageSize=1").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(second, page.GetProperty("items")[0].Int("id"));
        Assert.True(page.Bool("hasMore"));

        var page2 = await (await _admin.GetAsync("/api/stock/transactions?page=2&pageSize=1").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(first, page2.GetProperty("items")[0].Int("id"));

        var big = await (await _admin.GetAsync("/api/stock/transactions?pageSize=100000").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(100, big.Int("pageSize"));
    }

    // =====================================================
    // CREATE ORDER
    // =====================================================

    [Fact]
    public async Task Order_uses_database_prices_with_discount_rounding()
    {
        var brandId = await _data.Brand();
        // 99.99 with 15% off = 84.9915 -> 84.99 per piece
        var id = await _data.Product(brandId, price: 99.99m, cost: 50, discount: 15);
        await _data.Receive(id, 10);

        using var client = api.CreateAnonymousClient();
        var phone = TestData.NewPhone();

        var order = await (await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(phone, 169.98m, (id, 2)))
            .Expect(HttpStatusCode.Created)).ReadJson();

        Assert.Equal(169.98m, order.Dec("totalAmount"));
        Assert.Equal(0, order.Int("status")); // Pending

        var item = order.GetProperty("items")[0];
        Assert.Equal(84.99m, item.Dec("unitPrice"));

        // The customer must never see the cost price.
        Assert.False(item.TryGetProperty("actualPrice", out _));

        // The cost is still stored for profit reports.
        var storedCost = await api.Db(db => db.OrderItems.Where(i => i.OrderId == order.Int("id")).Select(i => i.ActualPrice).SingleAsync());
        Assert.Equal(50m, storedCost);

        Assert.Equal(8, await _data.Remaining(id));
    }

    [Fact]
    public async Task Order_is_rejected_when_the_price_changed()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 100, cost: 50);
        await _data.Receive(id, 10);

        using var client = api.CreateAnonymousClient();
        var body = await (await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(TestData.NewPhone(), 90, (id, 1)))
            .Expect(HttpStatusCode.BadRequest)).ReadJson();

        Assert.Contains("تغير في الاسعار", body.Str("message"));
        Assert.Equal(10, await _data.Remaining(id));
    }

    [Fact]
    public async Task Order_stock_rules()
    {
        var brandId = await _data.Brand();
        var limited = await _data.Product(brandId, price: 10, cost: 5, maxPerOrder: 2);
        var scarce = await _data.Product(brandId, price: 10, cost: 5);
        var empty = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(limited, 50);
        await _data.Receive(scarce, 3);

        using var client = api.CreateAnonymousClient();
        async Task<string> Rejected(decimal total, params (int, int)[] items) =>
            (await (await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(TestData.NewPhone(), total, items))
                .Expect(HttpStatusCode.BadRequest)).ReadJson()).Str("message")!;

        Assert.Contains("الحد الاقصي", await Rejected(30, (limited, 3)));
        Assert.Contains("هو 3 فقط", await Rejected(40, (scarce, 4)));
        Assert.Contains("غير متوفر", await Rejected(10, (empty, 1)));

        // Duplicate lines are combined before the checks: 2 + 2 > 3.
        Assert.Contains("هو 3 فقط", await Rejected(40, (scarce, 2), (scarce, 2)));

        await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(TestData.NewPhone(), 10, (999999, 1)))
            .Expect(HttpStatusCode.NotFound);

        // Exactly the remaining stock is fine and sells the product out.
        await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(TestData.NewPhone(), 30, (scarce, 3)))
            .Expect(HttpStatusCode.Created);
        Assert.Equal(0, await _data.Remaining(scarce));
        Assert.False(await _data.IsInStock(scarce));
    }

    [Theory]
    [InlineData("", "01011111111", "addr", "gov", "اسم العميل")]
    [InlineData("name", "", "addr", "gov", "رقم العميل")]
    [InlineData("name", "01011111111", "", "gov", "عنوان العميل")]
    [InlineData("name", "01011111111", "addr", "", "محافظة العميل")]
    public async Task Order_requires_client_details(string name, string phone, string address, string governorate, string message)
    {
        using var client = api.CreateAnonymousClient();

        var body = await (await client.PostAsJsonAsync("/api/orders", new
        {
            client = new { name, phoneNumber = phone, address, governorate },
            orderRequest = new { clientTotal = 10, items = new[] { new { productId = 1, quantity = 1 } } }
        }).Expect(HttpStatusCode.BadRequest)).ReadJson();

        Assert.Contains(message, body.Str("message"));
    }

    [Fact]
    public async Task Order_requires_items_with_positive_quantities()
    {
        using var client = api.CreateAnonymousClient();
        var phone = TestData.NewPhone();

        await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(phone, 0)).Expect(HttpStatusCode.BadRequest);
        await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(phone, 0, (1, 0))).Expect(HttpStatusCode.BadRequest);
        await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(phone, -5, (1, 1))).Expect(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Returning_customer_is_found_by_phone_and_updated()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(id, 10);
        var phone = TestData.NewPhone();

        using var client = api.CreateAnonymousClient();
        var first = await (await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(phone, 10, (id, 1)))
            .Expect(HttpStatusCode.Created)).ReadJson();

        var second = await (await client.PostAsJsonAsync("/api/orders", new
        {
            client = new { name = "اسم جديد", phoneNumber = " " + phone + " ", address = "عنوان جديد", governorate = "الجيزة" },
            orderRequest = new { clientTotal = 10, items = new[] { new { productId = id, quantity = 1 } } }
        }).Expect(HttpStatusCode.Created)).ReadJson();

        Assert.Equal(first.Int("clientId"), second.Int("clientId"));

        var found = await (await client.GetAsync($"/api/clients/by-phone/{phone}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal("اسم جديد", found.Str("name"));
        Assert.Equal("عنوان جديد", found.Str("address"));

        await client.GetAsync("/api/clients/by-phone/00000000000").Expect(HttpStatusCode.NotFound);

        var history = await (await _admin.GetAsync($"/api/orders/client/{first.Int("clientId")}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(2, history.GetArrayLength());
    }

    [Fact]
    public async Task New_order_emails_the_admin()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5, name: TestData.Unique("Emailed"));
        await _data.Receive(id, 5);

        var orderId = await _data.Order(20, (id, 2));

        var email = await api.Email.WaitFor(e => e.Subject.Contains($"#{orderId}"));
        Assert.NotNull(email);
        Assert.Equal(ApiFactory.NotificationEmail, email!.To);
        Assert.Contains("20.00", email.Body);
    }

    [Fact]
    public async Task Customer_input_is_html_encoded_in_the_admin_email()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(id, 5);

        using var client = api.CreateAnonymousClient();
        var order = await (await client.PostAsJsonAsync("/api/orders", new
        {
            client = new { name = "<script>alert(1)</script>", phoneNumber = TestData.NewPhone(), address = "a", governorate = "g" },
            orderRequest = new { clientTotal = 10, items = new[] { new { productId = id, quantity = 1 } } }
        }).Expect(HttpStatusCode.Created)).ReadJson();

        var email = await api.Email.WaitFor(e => e.Subject.Contains($"#{order.Int("id")}"));
        Assert.DoesNotContain("<script>", email!.Body);
        Assert.Contains("&lt;script&gt;", email.Body);
    }

    [Fact]
    public async Task Parallel_orders_never_oversell_the_last_pieces()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(id, 5);

        var attempts = Enumerable.Range(0, 12).Select(async _ =>
        {
            using var client = api.CreateAnonymousClient();
            var response = await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(TestData.NewPhone(), 10, (id, 1)));
            return response.StatusCode;
        });

        var results = await Task.WhenAll(attempts);

        Assert.Equal(5, results.Count(s => s == HttpStatusCode.Created));
        Assert.Equal(7, results.Count(s => s == HttpStatusCode.BadRequest));
        Assert.Equal(0, await _data.Remaining(id));
        Assert.False(await _data.IsInStock(id));
    }

    [Fact]
    public async Task Order_creation_is_rate_limited_per_ip()
    {
        using var client = api.CreateAnonymousClient(ApiFactory.NextIp());
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < 11; i++)
        {
            var response = await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(TestData.NewPhone(), 0, (999999, 1)));
            statuses.Add(response.StatusCode);
        }

        Assert.All(statuses.Take(10), s => Assert.Equal(HttpStatusCode.NotFound, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[10]);

        // Another visitor (IP) is not affected.
        using var other = api.CreateAnonymousClient();
        var ok = await other.PostAsJsonAsync("/api/orders", TestData.OrderBody(TestData.NewPhone(), 0, (999999, 1)));
        Assert.Equal(HttpStatusCode.NotFound, ok.StatusCode);
    }

    // =====================================================
    // ORDER LIFECYCLE
    // =====================================================

    [Fact]
    public async Task Cancelling_returns_stock_and_restoring_takes_it_again()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(id, 3);

        var orderId = await _data.Order(30, (id, 3));
        Assert.Equal(0, await _data.Remaining(id));
        Assert.False(await _data.IsInStock(id));

        await _admin.PutAsync($"/api/orders/{orderId}/cancel", null).Expect(HttpStatusCode.OK);
        Assert.Equal(3, await _data.Remaining(id));
        Assert.True(await _data.IsInStock(id));

        await _data.SetStatus(orderId, "Pending");
        Assert.Equal(0, await _data.Remaining(id));
        Assert.False(await _data.IsInStock(id));
    }

    [Fact]
    public async Task Restoring_a_cancelled_order_fails_if_the_stock_was_sold_meanwhile()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(id, 2);

        var first = await _data.Order(20, (id, 2));
        await _admin.PutAsync($"/api/orders/{first}/cancel", null).Expect(HttpStatusCode.OK);
        await _data.Order(20, (id, 2)); // someone else buys the returned pieces

        var body = await (await _admin.PutAsJsonAsync($"/api/orders/{first}/status", "Confirmed")
            .Expect(HttpStatusCode.BadRequest)).ReadJson();
        Assert.Contains("لا يمكن استرجاع الطلب", body.Str("message"));

        // Also through "complete".
        await _admin.PutAsync($"/api/orders/{first}/complete", null).Expect(HttpStatusCode.BadRequest);

        // Nothing changed: still cancelled, stock never negative.
        var order = await (await _admin.GetAsync($"/api/orders/{first}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal("Cancelled", order.Str("status"));
        Assert.Equal(0, await _data.Remaining(id));
    }

    [Fact]
    public async Task Status_updates_accept_only_real_statuses()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(id, 5);
        var orderId = await _data.Order(10, (id, 1));

        foreach (var bad in new[] { "99", "Lost", "" })
            await _admin.PutAsJsonAsync($"/api/orders/{orderId}/status", bad).Expect(HttpStatusCode.BadRequest);

        await _admin.PutAsJsonAsync($"/api/orders/{orderId}/status", "shipped").Expect(HttpStatusCode.OK);
        var order = await (await _admin.GetAsync($"/api/orders/{orderId}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal("Shipped", order.Str("status"));

        await _admin.PutAsJsonAsync("/api/orders/999999/status", "Shipped").Expect(HttpStatusCode.NotFound);
        await _admin.PutAsync("/api/orders/999999/cancel", null).Expect(HttpStatusCode.NotFound);
        await _admin.PutAsync("/api/orders/999999/complete", null).Expect(HttpStatusCode.NotFound);
        await _admin.GetAsync("/api/orders/999999").Expect(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Completing_an_order_confirms_it_and_texts_the_customer()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(id, 5);

        using var client = api.CreateAnonymousClient();
        var phone = TestData.NewPhone();
        var order = await (await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(phone, 10, (id, 1)))
            .Expect(HttpStatusCode.Created)).ReadJson();
        var orderId = order.Int("id");

        await _admin.PutAsync($"/api/orders/{orderId}/complete", null).Expect(HttpStatusCode.OK);

        SentSms? sms = null;
        for (var i = 0; i < 50 && sms == null; i++)
        {
            sms = api.Sms.Sent.FirstOrDefault(s => s.PhoneNumber == phone);
            if (sms == null) await Task.Delay(100);
        }

        Assert.NotNull(sms);
        Assert.Contains("تم تاكيد طلبكم", sms!.Message);

        // Completing again doesn't send a second SMS.
        await _admin.PutAsync($"/api/orders/{orderId}/complete", null).Expect(HttpStatusCode.OK);
        await Task.Delay(300);
        Assert.Single(api.Sms.Sent, s => s.PhoneNumber == phone);
    }

    [Fact]
    public async Task Orders_list_paging_and_filters()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(id, 10);

        var a = await _data.Order(10, (id, 1));
        var b = await _data.Order(10, (id, 1));
        await _data.SetStatus(b, "Delivered");

        var byId = await (await _admin.GetAsync($"/api/orders?orderId={a}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal([a], byId.GetProperty("items").EnumerateArray().Select(o => o.Int("id")));

        var delivered = await (await _admin.GetAsync("/api/orders?status=Delivered&pageSize=100").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Contains(delivered.GetProperty("items").EnumerateArray(), o => o.Int("id") == b);
        Assert.All(delivered.GetProperty("items").EnumerateArray(), o => Assert.Equal("Delivered", o.Str("status")));

        var first = await (await _admin.GetAsync("/api/orders?pageSize=1").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(b, first.GetProperty("items")[0].Int("id")); // newest first
        Assert.True(first.Bool("hasMore"));

        var order = await (await _admin.GetAsync($"/api/orders/{a}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(10m, order.GetProperty("items")[0].Dec("totalPrice"));
        Assert.False(string.IsNullOrEmpty(order.Str("clientName")));
    }

    // =====================================================
    // ALWAYS AVAILABLE
    // =====================================================

    [Fact]
    public async Task Always_available_product_sells_beyond_stock_and_stays_in_stock()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5, maxPerOrder: 5, alwaysAvailable: true);

        Assert.True(await _data.IsInStock(id));

        await _data.Order(30, (id, 3));
        Assert.Equal(-3, await _data.Remaining(id));
        Assert.True(await _data.IsInStock(id));

        // The per-order maximum still applies.
        using var client = api.CreateAnonymousClient();
        await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(TestData.NewPhone(), 60, (id, 6)))
            .Expect(HttpStatusCode.BadRequest);

        var row = (await (await _admin.GetAsync($"/api/stock/remaining?productId={id}").Expect(HttpStatusCode.OK)).ReadJson())[0];
        Assert.Equal("AlwaysAvailable", row.Str("availability"));
    }

    [Fact]
    public async Task Turning_always_available_off_lets_the_stock_decide_again()
    {
        var brandId = await _data.Brand();
        var name = TestData.Unique("aa");
        var id = await _data.Product(brandId, price: 10, cost: 5, alwaysAvailable: true, name: name);

        using (var form = TestData.ProductForm(name, brandId, 10, 5, availability: "ByStock"))
            await _admin.PutAsync($"/api/products/{id}", form).Expect(HttpStatusCode.NoContent);
        Assert.False(await _data.IsInStock(id));

        using var client = api.CreateAnonymousClient();
        await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(TestData.NewPhone(), 10, (id, 1)))
            .Expect(HttpStatusCode.BadRequest);

        using (var form = TestData.ProductForm(name, brandId, 10, 5, availability: "AlwaysAvailable"))
            await _admin.PutAsync($"/api/products/{id}", form).Expect(HttpStatusCode.NoContent);
        Assert.True(await _data.IsInStock(id));
    }

    [Fact]
    public async Task Restoring_a_cancelled_always_available_order_needs_no_stock()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 10, cost: 5, alwaysAvailable: true);

        var orderId = await _data.Order(10, (id, 1));
        await _admin.PutAsync($"/api/orders/{orderId}/cancel", null).Expect(HttpStatusCode.OK);
        await _data.SetStatus(orderId, "Pending");

        Assert.Equal(-1, await _data.Remaining(id));
    }
}
