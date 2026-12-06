using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PharmacyAPI.Models.Authentication;
using PharmacyAPI.Tests.Infrastructure;

namespace PharmacyAPI.Tests.Api;

[Collection(ApiCollection.Name)]
public class AuthAndUsersTests(ApiFactory api)
{
    private readonly HttpClient _admin = api.CreateAdminClient();

    private async Task<System.Text.Json.JsonElement> Login(string email, string password)
    {
        using var anon = api.CreateAnonymousClient();
        return await (await anon.PostAsJsonAsync("/api/users/login", new { email, password })
            .Expect(HttpStatusCode.OK)).ReadJson();
    }

    [Fact]
    public async Task Login_rejects_wrong_password_and_unknown_user()
    {
        Assert.False((await Login(ApiFactory.AdminEmail, "wrong")).Bool("isAuthSuccessful"));
        Assert.False((await Login("nobody@tests.local", "x")).Bool("isAuthSuccessful"));
    }

    [Fact]
    public async Task Token_from_login_opens_admin_endpoints()
    {
        var login = await Login(ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        using var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", login.Str("token"));

        await client.GetAsync("/api/orders").Expect(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refresh_token_rotates()
    {
        var login = await Login(ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        using var anon = api.CreateAnonymousClient();

        var refreshed = await (await anon.PostAsJsonAsync("/api/users/refresh", new
        {
            accessToken = login.Str("token"),
            refreshToken = login.Str("refreshToken")
        }).Expect(HttpStatusCode.OK)).ReadJson();

        Assert.False(string.IsNullOrEmpty(refreshed.Str("token")));
        Assert.NotEqual(login.Str("refreshToken"), refreshed.Str("refreshToken"));

        // The old refresh token can't be used twice.
        await anon.PostAsJsonAsync("/api/users/refresh", new
        {
            accessToken = login.Str("token"),
            refreshToken = login.Str("refreshToken")
        }).Expect(HttpStatusCode.Unauthorized);

        await anon.PostAsJsonAsync("/api/users/refresh", new { accessToken = "garbage", refreshToken = "x" })
            .Expect(HttpStatusCode.Unauthorized);

        // Keep the shared admin token's refresh token valid for other tests.
        _ = await Login(ApiFactory.AdminEmail, ApiFactory.AdminPassword);
    }

    [Fact]
    public async Task User_lifecycle()
    {
        var email = $"{Guid.NewGuid():N}@tests.local";

        var created = await (await _admin.PostAsJsonAsync("/api/users/addUser", new
        {
            name = "موظف",
            email,
            password = "Staff#12345",
            role = "Admin"
        }).Expect(HttpStatusCode.OK)).ReadJson();
        Assert.True(created.Bool("status"));
        var userId = created.Str("message")!;

        var duplicate = await (await _admin.PostAsJsonAsync("/api/users/addUser", new
        {
            name = "x", email, password = "Staff#12345", role = "Admin"
        }).Expect(HttpStatusCode.OK)).ReadJson();
        Assert.False(duplicate.Bool("status"));

        Assert.True((await Login(email, "Staff#12345")).Bool("isAuthSuccessful"));

        var user = await _admin.GetAsync($"/api/users/{userId}").Expect(HttpStatusCode.OK);
        var text = await user.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("refreshToken", text, StringComparison.OrdinalIgnoreCase);
        var userJson = await user.ReadJson();
        Assert.Equal(email, userJson.Str("email"));
        Assert.Equal(["Admin"], userJson.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));

        var list = await (await _admin.GetAsync("/api/users").Expect(HttpStatusCode.OK)).ReadJson();
        Assert.Contains(list.EnumerateArray(), u => u.Str("email") == email);
        Assert.DoesNotContain("passwordHash", list.ToString(), StringComparison.OrdinalIgnoreCase);

        await _admin.PutAsJsonAsync("/api/users/editUser", new { name = "اسم معدل", email, id = userId }).Expect(HttpStatusCode.OK);
        Assert.Equal("اسم معدل", (await (await _admin.GetAsync($"/api/users/{userId}")).ReadJson()).Str("name"));

        // Deactivate: can't log in, not listed.
        await _admin.PostAsJsonAsync("/api/users", new { id = userId, email, name = "x" }).Expect(HttpStatusCode.NoContent);
        Assert.False((await Login(email, "Staff#12345")).Bool("isAuthSuccessful"));
        await _admin.GetAsync($"/api/users/{userId}").Expect(HttpStatusCode.NotFound);

        // Adding the same e-mail again reactivates the account.
        var reactivated = await (await _admin.PostAsJsonAsync("/api/users/addUser", new
        {
            name = "رجع", email, password = "Staff#12345", role = "Admin"
        }).Expect(HttpStatusCode.OK)).ReadJson();
        Assert.True(reactivated.Bool("status"));
        Assert.True((await Login(email, "Staff#12345")).Bool("isAuthSuccessful"));

        await _admin.GetAsync("/api/users/no-such-id").Expect(HttpStatusCode.NotFound);
        await _admin.PutAsJsonAsync("/api/users/editUser", new { name = "x", email = "none@tests.local", id = "x" }).Expect(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Weak_password_is_rejected()
    {
        var result = await (await _admin.PostAsJsonAsync("/api/users/addUser", new
        {
            name = "x", email = $"{Guid.NewGuid():N}@tests.local", password = "123", role = "Admin"
        }).Expect(HttpStatusCode.OK)).ReadJson();

        Assert.False(result.Bool("status"));
    }

    [Fact]
    public async Task Roles_list_and_safe_delete()
    {
        var roles = (await (await _admin.GetAsync("/api/roles").Expect(HttpStatusCode.OK)).ReadJson())
            .EnumerateArray().Select(r => r.GetString()).ToList();
        Assert.Contains("Admin", roles);
        Assert.Contains("User", roles);

        // The admin role is in use.
        await _admin.DeleteAsync("/api/roles/role-admin").Expect(HttpStatusCode.Conflict);
        await _admin.DeleteAsync("/api/roles/no-such-role").Expect(HttpStatusCode.NotFound);

        using (var scope = api.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
            await manager.CreateAsync(new ApplicationRole { Id = "role-temp", Name = "Temp" });
        }

        await _admin.DeleteAsync("/api/roles/role-temp").Expect(HttpStatusCode.NoContent);

        roles = (await (await _admin.GetAsync("/api/roles").Expect(HttpStatusCode.OK)).ReadJson())
            .EnumerateArray().Select(r => r.GetString()).ToList();
        Assert.DoesNotContain("Temp", roles);
    }
}
