using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Tests.Infrastructure;

namespace PharmacyAPI.Tests.Api;

[Collection(ApiCollection.Name)]
public class CatalogTests(ApiFactory api)
{
    private readonly TestData _data = new(api);
    private readonly HttpClient _admin = api.CreateAdminClient();

    // A real (tiny) PNG, so uploads go through the actual file code.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static ByteArrayContent File(string name = "photo.png")
    {
        var content = new ByteArrayContent(Png);
        content.Headers.ContentType = new("image/png");
        return content;
    }

    // =====================================================
    // CATEGORIES
    // =====================================================

    [Fact]
    public async Task Category_crud_with_image()
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent("Skin Care"), "NameEn" },
            { new StringContent("العناية بالبشرة"), "NameAr" },
            { File(), "Image", "photo.png" }
        };

        var created = await (await _admin.PostAsync("/api/categories", form)
            .Expect(HttpStatusCode.Created)).ReadJson();
        var id = created.Int("id");

        Assert.StartsWith("/uploads/E_Commerce/categories/", created.Str("imageUrl"));

        var one = await (await _admin.GetAsync($"/api/categories/{id}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal("العناية بالبشرة", one.Str("nameAr"));

        using var update = new MultipartFormDataContent
        {
            { new StringContent("Skin"), "NameEn" },
            { new StringContent("بشرة"), "NameAr" }
        };
        await _admin.PutAsync($"/api/categories/{id}", update).Expect(HttpStatusCode.OK);

        using var anon = api.CreateAnonymousClient();
        var all = await (await anon.GetAsync("/api/categories").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Contains(all.EnumerateArray(), c => c.Int("id") == id && c.Str("nameEn") == "Skin");

        await _admin.DeleteAsync($"/api/categories/{id}").Expect(HttpStatusCode.NoContent);
        await _admin.GetAsync($"/api/categories/{id}").Expect(HttpStatusCode.NotFound);

        all = await (await anon.GetAsync("/api/categories").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.DoesNotContain(all.EnumerateArray(), c => c.Int("id") == id);
    }

    [Fact]
    public async Task Category_validation()
    {
        using var empty = new MultipartFormDataContent { { new StringContent(""), "NameEn" } };
        await _admin.PostAsync("/api/categories", empty).Expect(HttpStatusCode.BadRequest);

        using var badImage = new MultipartFormDataContent
        {
            { new StringContent("x"), "NameEn" },
            { new ByteArrayContent([1, 2, 3]), "Image", "virus.exe" }
        };
        await _admin.PostAsync("/api/categories", badImage).Expect(HttpStatusCode.BadRequest);

        using var update = new MultipartFormDataContent { { new StringContent("x"), "NameEn" } };
        await _admin.PutAsync("/api/categories/999999", update).Expect(HttpStatusCode.NotFound);
        await _admin.DeleteAsync("/api/categories/999999").Expect(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Menu_lists_categories_with_their_subcategories()
    {
        var categoryId = await _data.Category();
        var subId = await _data.SubCategory(categoryId);

        using var anon = api.CreateAnonymousClient();
        var menu = await (await anon.GetAsync("/api/categories/menu").Expect(HttpStatusCode.OK)).ReadJson();

        var category = menu.EnumerateArray().Single(c => c.Int("id") == categoryId);
        Assert.Contains(category.GetProperty("subCategories").EnumerateArray(), s => s.Int("id") == subId);
    }

    [Fact]
    public async Task Deleting_a_category_deletes_its_subcategories_and_products()
    {
        var brandId = await _data.Brand();
        var categoryId = await _data.Category();
        var subId = await _data.SubCategory(categoryId);
        var productId = await _data.Product(brandId, subCategoryIds: subId);

        await _admin.DeleteAsync($"/api/categories/{categoryId}").Expect(HttpStatusCode.NoContent);

        await _admin.GetAsync($"/api/subcategory/{subId}").Expect(HttpStatusCode.NotFound);
        await _admin.GetAsync($"/api/products/{productId}").Expect(HttpStatusCode.NotFound);
    }

    // =====================================================
    // SUBCATEGORIES
    // =====================================================

    [Fact]
    public async Task Subcategory_crud_and_product_links()
    {
        var brandId = await _data.Brand();
        var categoryId = await _data.Category();
        var otherCategoryId = await _data.Category();
        var p1 = await _data.Product(brandId);
        var p2 = await _data.Product(brandId);

        var created = await (await _admin.PostAsJsonAsync("/api/subcategory",
            new { nameEn = "Serums", nameAr = "سيرم", categoryId })
            .Expect(HttpStatusCode.Created)).ReadJson();
        var subId = created.Int("id");

        // Same name in the same category is a duplicate...
        await _admin.PostAsJsonAsync("/api/subcategory",
            new { nameEn = "Serums", nameAr = "سيرم", categoryId }).Expect(HttpStatusCode.Conflict);

        // ...but allowed in another category.
        await _admin.PostAsJsonAsync("/api/subcategory",
            new { nameEn = "Serums", nameAr = "سيرم", categoryId = otherCategoryId }).Expect(HttpStatusCode.Created);

        await _admin.PostAsJsonAsync("/api/subcategory",
            new { nameEn = "x", nameAr = "x", categoryId = 999999 }).Expect(HttpStatusCode.NotFound);

        // Links
        await _admin.PostAsync($"/api/subcategory/{subId}/products/{p1}", null).Expect(HttpStatusCode.OK);
        await _admin.PostAsync($"/api/subcategory/{subId}/products/{p1}", null).Expect(HttpStatusCode.OK); // idempotent
        await _admin.PostAsync($"/api/subcategory/{subId}/products/999999", null).Expect(HttpStatusCode.NotFound);

        var sub = await (await _admin.GetAsync($"/api/subcategory/{subId}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal([p1], sub.GetProperty("productIds").EnumerateArray().Select(x => x.GetInt32()));

        await _admin.PutAsJsonAsync($"/api/subcategory/{subId}/products", new[] { p2 }).Expect(HttpStatusCode.NoContent);
        sub = await (await _admin.GetAsync($"/api/subcategory/{subId}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal([p2], sub.GetProperty("productIds").EnumerateArray().Select(x => x.GetInt32()));

        await _admin.PutAsJsonAsync($"/api/subcategory/{subId}/products", new[] { p2, 999999 }).Expect(HttpStatusCode.NotFound);

        await _admin.DeleteAsync($"/api/subcategory/{subId}/products/{p2}").Expect(HttpStatusCode.NoContent);
        await _admin.DeleteAsync($"/api/subcategory/{subId}/products/{p2}").Expect(HttpStatusCode.NotFound);

        // Update + list by category
        await _admin.PutAsJsonAsync($"/api/subcategory/{subId}",
            new { nameEn = "Serums 2", nameAr = "سيرم ٢", categoryId }).Expect(HttpStatusCode.NoContent);

        var byCategory = await (await _admin.GetAsync($"/api/subcategory/category/{categoryId}")
            .Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Contains(byCategory.EnumerateArray(), s => s.Str("nameEn") == "Serums 2");

        await _admin.PutAsJsonAsync("/api/subcategory/999999",
            new { nameEn = "x", nameAr = "x", categoryId }).Expect(HttpStatusCode.NotFound);
        await _admin.PostAsJsonAsync("/api/subcategory",
            new { nameEn = "", nameAr = "", categoryId }).Expect(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Deleting_a_subcategory_deletes_products_that_have_no_other_subcategory()
    {
        var brandId = await _data.Brand();
        var categoryId = await _data.Category();
        var sub1 = await _data.SubCategory(categoryId);
        var sub2 = await _data.SubCategory(categoryId);

        var onlyInSub1 = await _data.Product(brandId, subCategoryIds: sub1);
        var inBoth = await _data.Product(brandId, subCategoryIds: [sub1, sub2]);

        await _admin.DeleteAsync($"/api/subcategory/{sub1}").Expect(HttpStatusCode.NoContent);
        await _admin.DeleteAsync($"/api/subcategory/{sub1}").Expect(HttpStatusCode.NotFound);

        await _admin.GetAsync($"/api/products/{onlyInSub1}").Expect(HttpStatusCode.NotFound);

        var survivor = await (await _admin.GetAsync($"/api/products/{inBoth}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal([sub2], survivor.GetProperty("subCategories").EnumerateArray().Select(s => s.Int("id")));
    }

    // =====================================================
    // BRANDS
    // =====================================================

    [Fact]
    public async Task Brand_crud_and_delete_cascades_to_products()
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent("La Roche"), "NameEn" },
            { new StringContent("لاروش"), "NameAr" },
            { File(), "Image", "logo.png" }
        };

        var brand = await (await _admin.PostAsync("/api/brands", form).Expect(HttpStatusCode.Created)).ReadJson();
        var brandId = brand.Int("id");
        Assert.StartsWith("/uploads/E_Commerce/brands/", brand.Str("imageUrl"));

        var productId = await _data.Product(brandId);

        using var update = new MultipartFormDataContent
        {
            { new StringContent("La Roche-Posay"), "NameEn" },
            { new StringContent("لاروش بوزيه"), "NameAr" }
        };
        await _admin.PutAsync($"/api/brands/{brandId}", update).Expect(HttpStatusCode.OK);

        var one = await (await _admin.GetAsync($"/api/brands/{brandId}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal("La Roche-Posay", one.Str("nameEn"));
        Assert.Equal(brand.Str("imageUrl"), one.Str("imageUrl")); // image kept when not re-uploaded

        await _admin.DeleteAsync($"/api/brands/{brandId}").Expect(HttpStatusCode.NoContent);
        await _admin.DeleteAsync($"/api/brands/{brandId}").Expect(HttpStatusCode.NotFound);
        await _admin.GetAsync($"/api/brands/{brandId}").Expect(HttpStatusCode.NotFound);
        await _admin.GetAsync($"/api/products/{productId}").Expect(HttpStatusCode.NotFound);

        using var missing = new MultipartFormDataContent { { new StringContent("x"), "NameEn" } };
        await _admin.PutAsync("/api/brands/999999", missing).Expect(HttpStatusCode.NotFound);
    }

    // =====================================================
    // PRODUCTS
    // =====================================================

    [Fact]
    public async Task Product_create_read_update_delete()
    {
        var brandId = await _data.Brand();
        var categoryId = await _data.Category();
        var subId = await _data.SubCategory(categoryId);
        var name = TestData.Unique("Serum");

        using var form = TestData.ProductForm(name, brandId, price: 250, cost: 150, discount: 10,
            maxPerOrder: 3, subCategoryIds: [subId]);
        form.Add(File(), "Image", "serum.png");

        var created = await (await _admin.PostAsync("/api/products", form).Expect(HttpStatusCode.Created)).ReadJson();
        var id = created.Int("id");
        Assert.StartsWith("/uploads/E_Commerce/products/", created.Str("imageUrl"));

        var product = await (await _admin.GetAsync($"/api/products/{id}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(250m, product.Dec("price"));
        Assert.Equal(150m, product.Dec("actualPrice"));
        Assert.Equal(10m, product.Dec("discountPercentage"));
        Assert.Equal(3, product.Int("stockQuantity"));
        Assert.Equal(brandId, product.Int("brandId"));
        Assert.Equal([subId], product.GetProperty("subCategories").EnumerateArray().Select(s => s.Int("id")));

        // Duplicate English name
        using (var dup = TestData.ProductForm(name, brandId, 100, 50))
            await _admin.PostAsync("/api/products", dup).Expect(HttpStatusCode.Conflict);

        using (var update = TestData.ProductForm(name + "-v2", brandId, 300, 150, subCategoryIds: []))
            await _admin.PutAsync($"/api/products/{id}", update).Expect(HttpStatusCode.NoContent);

        product = await (await _admin.GetAsync($"/api/products/{id}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(name + "-v2", product.Str("nameEn"));
        Assert.Equal(300m, product.Dec("price"));
        Assert.Equal(created.Str("imageUrl"), product.Str("imageUrl"));
        Assert.Empty(product.GetProperty("subCategories").EnumerateArray());

        await _admin.DeleteAsync($"/api/products/{id}").Expect(HttpStatusCode.NoContent);
        await _admin.DeleteAsync($"/api/products/{id}").Expect(HttpStatusCode.NotFound);
        await _admin.GetAsync($"/api/products/{id}").Expect(HttpStatusCode.NotFound);

        using (var update = TestData.ProductForm("x", brandId, 1, 1))
            await _admin.PutAsync($"/api/products/{id}", update).Expect(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(100, -1, 0, "سعر الشراء")]      // negative cost
    [InlineData(-5, 0, 0, "السعر")]               // negative price
    [InlineData(100, 50, 101, "النسبه")]          // discount > 100
    [InlineData(100, 95, 10, "السعر الفعلي")]      // cost above the price after discount
    public async Task Product_validation(decimal price, decimal cost, decimal discount, string messagePart)
    {
        var brandId = await _data.Brand();

        using var form = TestData.ProductForm(TestData.Unique("bad"), brandId, price, cost, discount);
        var body = await (await _admin.PostAsync("/api/products", form).Expect(HttpStatusCode.Conflict)).ReadJson();

        Assert.Contains(messagePart, body.Str("message"));
    }

    [Fact]
    public async Task Product_with_unknown_brand_subcategory_or_bad_image_is_rejected()
    {
        var brandId = await _data.Brand();

        using (var form = TestData.ProductForm(TestData.Unique("p"), 999999, 100, 50))
            await _admin.PostAsync("/api/products", form).Expect(HttpStatusCode.NotFound);

        using (var form = TestData.ProductForm(TestData.Unique("p"), brandId, 100, 50, subCategoryIds: [999999]))
            await _admin.PostAsync("/api/products", form).Expect(HttpStatusCode.NotFound);

        using (var form = TestData.ProductForm(TestData.Unique("p"), brandId, 100, 50))
        {
            form.Add(new ByteArrayContent([1, 2, 3]), "Image", "script.exe");
            await _admin.PostAsync("/api/products", form).Expect(HttpStatusCode.BadRequest);
        }

        // Model validation: the name is required.
        using (var form = TestData.ProductForm("", brandId, 100, 50))
            await _admin.PostAsync("/api/products", form).Expect(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task New_product_is_out_of_stock_until_stock_is_received()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId);

        Assert.False(await _data.IsInStock(id));

        await _data.Receive(id, 5);
        Assert.True(await _data.IsInStock(id));
    }

    [Fact]
    public async Task In_stock_follows_the_availability_state()
    {
        var brandId = await _data.Brand();
        var name = TestData.Unique("p");
        var id = await _data.Product(brandId, name: name);
        await _data.Receive(id, 5);

        async Task Save(string? availability)
        {
            using var form = TestData.ProductForm(name, brandId, 100, 60, availability: availability);
            await _admin.PutAsync($"/api/products/{id}", form).Expect(HttpStatusCode.NoContent);
        }

        // Unavailable: out of stock even with stock on hand, and can't be ordered.
        await Save("Unavailable");
        Assert.False(await _data.IsInStock(id));
        using (var client = api.CreateAnonymousClient())
        {
            await client.PostAsJsonAsync("/api/orders", TestData.OrderBody(TestData.NewPhone(), 100, (id, 1)))
                .Expect(HttpStatusCode.BadRequest);
        }

        // Not sending it keeps it as it was (unavailable).
        await Save(null);
        Assert.False(await _data.IsInStock(id));

        // By stock with stock on hand: in stock; the admin view shows the state.
        await Save("ByStock");
        Assert.True(await _data.IsInStock(id));
        var admin = await (await _admin.GetAsync($"/api/products/{id}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal("ByStock", admin.Str("availability"));
        Assert.True(admin.Bool("isInStock"));

        // Sell everything: out of stock, unless always available.
        await _data.SetStatus(await _data.Order(500, (id, 5)), "Confirmed");
        Assert.False(await _data.IsInStock(id));
        await Save("AlwaysAvailable");
        Assert.True(await _data.IsInStock(id));

        // The numeric value is accepted too (2 = Unavailable).
        await Save("2");
        Assert.False(await _data.IsInStock(id));

        // A new product: unavailable is out of stock, always available is in stock.
        using (var form = TestData.ProductForm(TestData.Unique("p"), brandId, 100, 60, availability: "Unavailable"))
        {
            var created = await (await _admin.PostAsync("/api/products", form).Expect(HttpStatusCode.Created)).ReadJson();
            Assert.False(await _data.IsInStock(created.Int("id")));
        }
        Assert.True(await _data.IsInStock(await _data.Product(brandId, alwaysAvailable: true)));
    }

    [Fact]
    public async Task Cost_price_is_hidden_from_visitors_everywhere()
    {
        var brandId = await _data.Brand();
        var categoryId = await _data.Category();
        var subId = await _data.SubCategory(categoryId);
        var name = TestData.Unique("Hidden");
        var id = await _data.Product(brandId, price: 100, cost: 60, discount: 5, name: name, subCategoryIds: subId);
        var other = await _data.Product(brandId, subCategoryIds: subId);

        using var anon = api.CreateAnonymousClient();

        string[] urls =
        [
            $"/api/products/{id}",
            "/api/products",
            $"/api/products?brandId={brandId}",
            "/api/products/new",
            "/api/products/discounted",
            $"/api/products/by-name?name={name}",
            $"/api/products/bySubID/{subId}/{other}"
        ];

        foreach (var url in urls)
        {
            var text = await (await anon.GetAsync(url).Expect(HttpStatusCode.OK)).Content.ReadAsStringAsync();
            Assert.DoesNotContain("actualPrice", text, StringComparison.OrdinalIgnoreCase);
        }

        var cart = await anon.PostAsJsonAsync("/api/products/cart", new { productIds = new[] { id } })
            .Expect(HttpStatusCode.OK);
        Assert.DoesNotContain("actualPrice", await cart.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // The admin sees it.
        var admin = await (await _admin.GetAsync($"/api/products/{id}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(60m, admin.Dec("actualPrice"));
    }

    [Fact]
    public async Task Product_listing_filters_and_paging()
    {
        var brandId = await _data.Brand();
        var categoryId = await _data.Category();
        var subId = await _data.SubCategory(categoryId);

        var plain = await _data.Product(brandId, subCategoryIds: subId);
        var offer = await _data.Product(brandId, discount: 20, subCategoryIds: subId);

        using var anon = api.CreateAnonymousClient();

        async Task<int[]> Ids(string url) =>
            (await (await anon.GetAsync(url).Expect(HttpStatusCode.OK)).ReadJson())
                .GetProperty("items").EnumerateArray().Select(p => p.Int("id")).ToArray();

        Assert.Equal([offer, plain], await Ids($"/api/products?brandId={brandId}"));
        Assert.Equal([offer, plain], await Ids($"/api/products?subCategoryId={subId}"));
        Assert.Equal([offer, plain], await Ids($"/api/products?categoryId={categoryId}"));
        Assert.Equal([offer], await Ids($"/api/products?brandId={brandId}&offers=true"));

        var page = await (await anon.GetAsync($"/api/products?brandId={brandId}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(2, page.Int("totalCount"));
        Assert.Equal(1, page.Int("totalPages"));
        Assert.False(page.Bool("hasMore"));

        Assert.Empty(await Ids($"/api/products?brandId={brandId}&page=99"));

        var discounted = await (await anon.GetAsync("/api/products/discounted").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Contains(discounted.EnumerateArray(), p => p.Int("id") == offer);
        Assert.DoesNotContain(discounted.EnumerateArray(), p => p.Int("id") == plain);

        var related = await (await anon.GetAsync($"/api/products/bySubID/{subId}/{plain}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal([offer], related.EnumerateArray().Select(p => p.Int("id")));
    }

    [Fact]
    public async Task Admin_changes_are_visible_immediately_despite_the_catalog_cache()
    {
        var brandId = await _data.Brand();
        var id = await _data.Product(brandId, price: 100, cost: 50);

        using var anon = api.CreateAnonymousClient();
        var before = await (await anon.GetAsync($"/api/products/{id}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(100m, before.Dec("price"));

        using (var form = TestData.ProductForm(TestData.Unique("p"), brandId, 120, 50))
            await _admin.PutAsync($"/api/products/{id}", form).Expect(HttpStatusCode.NoContent);

        var after = await (await anon.GetAsync($"/api/products/{id}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(120m, after.Dec("price"));
    }

    [Fact]
    public async Task Search_by_name_treats_wildcards_literally()
    {
        var brandId = await _data.Brand();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var match = await _data.Product(brandId, name: $"Vitamin C 100% {tag}");
        await _data.Product(brandId, name: $"Vitamin C 1000 {tag}");

        using var anon = api.CreateAnonymousClient();

        var found = await (await anon.GetAsync($"/api/products/by-name?name={Uri.EscapeDataString("100% " + tag)}")
            .Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal([match], found.EnumerateArray().Select(p => p.Int("id")));

        var none = await (await anon.GetAsync($"/api/products/by-name?name={Uri.EscapeDataString("_____" + tag)}")
            .Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Empty(none.EnumerateArray());

        await anon.GetAsync("/api/products/by-name?name=").Expect(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Check_name_cart_admin_list_and_remove_discount()
    {
        var brandId = await _data.Brand();
        var name = TestData.Unique("Check");
        var id = await _data.Product(brandId, discount: 15, name: name);

        var exists = await (await _admin.GetAsync($"/api/products/check-name?name={name}").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.True(exists.Bool("exists"));
        var missing = await (await _admin.GetAsync("/api/products/check-name?name=nope-" + Guid.NewGuid()).Expect(HttpStatusCode.OK)).ReadJson();
        Assert.False(missing.Bool("exists"));

        using var anon = api.CreateAnonymousClient();
        var cart = await (await anon.PostAsJsonAsync("/api/products/cart", new { productIds = new[] { id, id, -1, 999999 } })
            .Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal([id], cart.EnumerateArray().Select(p => p.Int("id")));

        var emptyCart = await (await anon.PostAsJsonAsync("/api/products/cart", new { productIds = Array.Empty<int>() })
            .Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Empty(emptyCart.EnumerateArray());

        var adminList = await (await _admin.GetAsync("/api/products/admin").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Contains(adminList.EnumerateArray(), p => p.Int("id") == id);

        var removed = await (await _admin.PutAsync($"/api/products/{id}/remove-discount", null).Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Equal(0m, removed.Dec("discountPercentage"));
        await _admin.PutAsync("/api/products/999999/remove-discount", null).Expect(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Best_sellers_rank_by_confirmed_orders_and_only_in_stock()
    {
        var brandId = await _data.Brand();
        var popular = await _data.Product(brandId, price: 10, cost: 5);
        var lessPopular = await _data.Product(brandId, price: 10, cost: 5);
        await _data.Receive(popular, 100);
        await _data.Receive(lessPopular, 100);

        for (var i = 0; i < 3; i++)
            await _data.SetStatus(await _data.Order(10, (popular, 1)), "Confirmed");
        await _data.SetStatus(await _data.Order(10, (lessPopular, 1)), "Confirmed");
        await _data.Order(10, (lessPopular, 1)); // pending orders don't count

        using var anon = api.CreateAnonymousClient();
        var best = (await (await anon.GetAsync("/api/products/best-sellers?count=100").Expect(HttpStatusCode.OK)).ReadJson())
            .EnumerateArray().Select(p => p.Int("id")).ToList();

        Assert.True(best.IndexOf(popular) >= 0 && best.IndexOf(popular) < best.IndexOf(lessPopular));
    }

    // =====================================================
    // SLIDER
    // =====================================================

    [Fact]
    public async Task Slider_create_list_update()
    {
        using var form = new MultipartFormDataContent { { File(), "Image", "banner.png" } };
        var slider = await (await _admin.PostAsync("/api/slider", form).Expect(HttpStatusCode.OK)).ReadJson();
        var id = slider.Int("id");
        Assert.StartsWith("/uploads/E_Commerce/sliders/", slider.Str("imageUrl"));

        using var anon = api.CreateAnonymousClient();
        var all = await (await anon.GetAsync("/api/slider").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Contains(all.EnumerateArray(), s => s.Int("id") == id);

        using var update = new MultipartFormDataContent { { File(), "Image", "banner2.png" } };
        await _admin.PutAsync($"/api/slider/{id}", update).Expect(HttpStatusCode.OK);

        var updated = (await (await anon.GetAsync("/api/slider").Expect(HttpStatusCode.OK)).ReadJson())
            .EnumerateArray().Single(s => s.Int("id") == id);
        Assert.NotEqual(slider.Str("imageUrl"), updated.Str("imageUrl"));

        using var missing = new MultipartFormDataContent { { File(), "Image", "b.png" } };
        await _admin.PutAsync("/api/slider/999999", missing).Expect(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Uploaded_files_are_written_and_replaced_files_are_deleted()
    {
        var brandId = await _data.Brand();
        var name = TestData.Unique("img");

        using var form = TestData.ProductForm(name, brandId, 100, 50);
        form.Add(File(), "Image", "a.png");
        var first = (await (await _admin.PostAsync("/api/products", form).Expect(HttpStatusCode.Created)).ReadJson());
        var id = first.Int("id");

        var uploadRoot = Environment.GetEnvironmentVariable("FileStorage__UploadPath")!;
        string PathOf(string url) => System.IO.Path.Combine(uploadRoot, url["/uploads/E_Commerce/".Length..]);

        Assert.True(System.IO.File.Exists(PathOf(first.Str("imageUrl")!)));

        using var update = TestData.ProductForm(name, brandId, 100, 50);
        update.Add(File(), "Image", "b.jfif"); // .jfif is stored as .jpg
        await _admin.PutAsync($"/api/products/{id}", update).Expect(HttpStatusCode.NoContent);

        var newUrl = await api.Db(db => db.Products.Where(p => p.Id == id).Select(p => p.ImageUrl).SingleAsync());
        Assert.EndsWith(".jpg", newUrl);
        Assert.True(System.IO.File.Exists(PathOf(newUrl!)));
        Assert.False(System.IO.File.Exists(PathOf(first.Str("imageUrl")!)));
    }
}
