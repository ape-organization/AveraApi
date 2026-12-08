using System.Globalization;
using System.Net;
using System.Net.Http.Json;

namespace PharmacyAPI.Tests.Infrastructure;

/// <summary>
/// Creates catalog data through the real API, with unique names so
/// tests never collide with each other.
/// </summary>
public sealed class TestData
{
    private readonly ApiFactory _api;
    private readonly HttpClient _admin;

    public TestData(ApiFactory api)
    {
        _api = api;
        _admin = api.CreateAdminClient();
    }

    public static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 13)];

    public static string NewPhone() =>
        "010" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);

    public async Task<int> Brand(string? name = null)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(name ?? Unique("brand")), "NameEn" },
            { new StringContent("براند"), "NameAr" }
        };

        var response = await _admin.PostAsync("/api/brands", form).Expect(HttpStatusCode.Created);
        return (await response.ReadJson()).Int("id");
    }

    public async Task<int> Category()
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(Unique("cat")), "NameEn" },
            { new StringContent("قسم"), "NameAr" }
        };

        var response = await _admin.PostAsync("/api/categories", form).Expect(HttpStatusCode.Created);
        return (await response.ReadJson()).Int("id");
    }

    public async Task<int> SubCategory(int categoryId)
    {
        var response = await _admin.PostAsJsonAsync("/api/subcategory", new
        {
            nameEn = Unique("sub"),
            nameAr = "فرعي",
            categoryId
        }).Expect(HttpStatusCode.Created);

        return (await response.ReadJson()).Int("id");
    }

    public async Task<int> Product(
        int brandId,
        decimal price = 100,
        decimal cost = 60,
        decimal discount = 0,
        int maxPerOrder = 0,
        bool alwaysAvailable = false,
        string? name = null,
        params int[] subCategoryIds)
    {
        using var form = ProductForm(
            name ?? Unique("prod"), brandId, price, cost, discount, maxPerOrder,
            alwaysAvailable, subCategoryIds);

        var response = await _admin.PostAsync("/api/products", form).Expect(HttpStatusCode.Created);
        return (await response.ReadJson()).Int("id");
    }

    public static MultipartFormDataContent ProductForm(
        string nameEn,
        int brandId,
        decimal price,
        decimal cost,
        decimal discount = 0,
        int maxPerOrder = 0,
        bool alwaysAvailable = false,
        int[]? subCategoryIds = null,
        string nameAr = "منتج",
        bool? isAvailable = true)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(nameEn), "NameEn" },
            { new StringContent(nameAr), "NameAr" },
            { new StringContent(price.ToString(CultureInfo.InvariantCulture)), "Price" },
            { new StringContent(cost.ToString(CultureInfo.InvariantCulture)), "ActualPrice" },
            { new StringContent(discount.ToString(CultureInfo.InvariantCulture)), "DiscountPercentage" },
            { new StringContent(maxPerOrder.ToString(CultureInfo.InvariantCulture)), "StockQuantity" },
            { new StringContent(alwaysAvailable ? "true" : "false"), "AlwaysAvailable" },
            { new StringContent(brandId.ToString(CultureInfo.InvariantCulture)), "BrandId" }
        };

        // Null = leave the field out (an update keeps the current value).
        if (isAvailable.HasValue)
            form.Add(new StringContent(isAvailable.Value ? "true" : "false"), "IsAvailable");

        foreach (var id in subCategoryIds ?? [])
            form.Add(new StringContent(id.ToString(CultureInfo.InvariantCulture)), "SubCategoryIds");

        return form;
    }

    public async Task<int> Receive(int productId, int quantity, decimal? unitCost = null, bool paidFromCash = true)
    {
        var response = await _admin.PostAsJsonAsync("/api/stock/transactions", new
        {
            paidFromCash,
            items = new[] { new { productId, quantity, unitCost } }
        }).Expect(HttpStatusCode.Created);

        return (await response.ReadJson()).Int("id");
    }

    public static object OrderBody(string phone, decimal total, params (int ProductId, int Quantity)[] items) => new
    {
        client = new
        {
            name = "عميل تجربة",
            phoneNumber = phone,
            address = "شارع التجربة",
            governorate = "القاهرة",
            email = (string?)null
        },
        orderRequest = new
        {
            clientTotal = total,
            items = items.Select(i => new { productId = i.ProductId, quantity = i.Quantity })
        }
    };

    /// <summary>Places an order as a store visitor and returns the order id.</summary>
    public async Task<int> Order(decimal total, params (int ProductId, int Quantity)[] items)
    {
        using var client = _api.CreateAnonymousClient();

        var response = await client.PostAsJsonAsync("/api/orders", OrderBody(NewPhone(), total, items))
            .Expect(HttpStatusCode.Created);

        return (await response.ReadJson()).Int("id");
    }

    public async Task SetStatus(int orderId, string status)
    {
        await _admin.PutAsJsonAsync($"/api/orders/{orderId}/status", status).Expect(HttpStatusCode.OK);
    }

    public async Task<int> Remaining(int productId)
    {
        var rows = await (await _admin.GetAsync($"/api/stock/remaining?productId={productId}")
            .Expect(HttpStatusCode.OK)).ReadJson();

        return rows[0].Int("remaining");
    }

    // What the store shows: read through the (cached) public endpoint.
    public async Task<bool> IsInStock(int productId)
    {
        using var client = _api.CreateAnonymousClient();

        var product = await (await client.GetAsync($"/api/products/{productId}")
            .Expect(HttpStatusCode.OK)).ReadJson();

        return product.Bool("isInStock");
    }
}
