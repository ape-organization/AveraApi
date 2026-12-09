using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PharmacyAPI.Data;
using PharmacyAPI.Models.Authentication;
using PharmacyAPI.Services;
using PharmacyAPI.Services.Interfaces;

namespace PharmacyAPI.Tests.Infrastructure;

/// <summary>
/// Hosts the real API (real Program.cs, real SQL Server, real migrations)
/// against a throwaway database that is dropped when the tests finish.
///
/// Nothing leaves the machine: e-mail is replaced with an in-memory fake
/// and the SMS provider's HTTP calls are answered by a fake handler.
///
/// SQL Server: TEST_SQL_CONNECTION (without a database name), default
/// "Server=localhost;Trusted_Connection=True;TrustServerCertificate=True;".
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@tests.local";
    public const string AdminPassword = "Admin#12345";
    public const string NotificationEmail = "orders@tests.local";

    private readonly string _uploadPath =
        Path.Combine(Path.GetTempPath(), "pharmacyapi-tests-" + Guid.NewGuid().ToString("N"));

    private static int _ipCounter;

    public string DatabaseName { get; } = "PharmacyApiTests_" + Guid.NewGuid().ToString("N");

    public FakeEmailService Email { get; } = new();

    public FakeSmsHandler Sms { get; } = new();

    public string AdminToken { get; private set; } = string.Empty;

    public ApiFactory()
    {
        var server = Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION")
            ?? "Server=localhost;Trusted_Connection=True;TrustServerCertificate=True;";

        // Environment variables are read by WebApplication.CreateBuilder,
        // before any of Program.cs runs, so they win over appsettings.json.
        Environment.SetEnvironmentVariable(
            "ConnectionStrings__DefaultConnection",
            $"{server.TrimEnd(';')};Database={DatabaseName};");
        Environment.SetEnvironmentVariable("FileStorage__UploadPath", _uploadPath);
        Environment.SetEnvironmentVariable("InventoryAnalytics__CacheMinutes", "0");
        Environment.SetEnvironmentVariable("Orders__AdminNotificationEmail", NotificationEmail);
        Environment.SetEnvironmentVariable("SmsIntegration__Link", "http://sms.tests.local/");
        Environment.SetEnvironmentVariable("SmsIntegration__ErrorEmail", "errors@tests.local");
        Environment.SetEnvironmentVariable("SmsIntegration__Token", "test-sms-token");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailService>();
            services.AddSingleton<IEmailService>(Email);

            // Keep the real SmsIntegrationService (OTP logic), fake only the network.
            services
                .AddHttpClient<ISmsIntegrationService, SmsIntegrationService>()
                .ConfigurePrimaryHttpMessageHandler(() => Sms);
        });
    }

    public async Task InitializeAsync()
    {
        // Starts the app: Program.cs applies every migration to the new database.
        using var _ = CreateClient();

        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var admin = new ApplicationUser
        {
            UserName = AdminEmail,
            Email = AdminEmail,
            Name = "Test Admin",
            IsActive = true
        };

        var created = await users.CreateAsync(admin, AdminPassword);
        Assert.True(created.Succeeded, string.Join(", ", created.Errors.Select(e => e.Description)));
        await users.AddToRoleAsync(admin, "Admin");

        using var client = CreateAnonymousClient();
        var login = await client.PostAsJsonAsync("/api/users/login",
            new { email = AdminEmail, password = AdminPassword });
        var body = await login.ReadJson();

        Assert.True(body.GetProperty("isAuthSuccessful").GetBoolean());
        AdminToken = body.GetProperty("token").GetString()!;
    }

    public new async Task DisposeAsync()
    {
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();
            await db.Database.EnsureDeletedAsync();
        }

        await base.DisposeAsync();

        try { Directory.Delete(_uploadPath, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    /// <summary>
    /// A visitor without a token. Every client gets its own IP
    /// (X-Forwarded-For), so per-IP rate limits don't leak between tests.
    /// </summary>
    public HttpClient CreateAnonymousClient(string? ip = null)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", ip ?? NextIp());
        return client;
    }

    public HttpClient CreateAdminClient()
    {
        var client = CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", AdminToken);
        return client;
    }

    public static string NextIp()
    {
        var n = Interlocked.Increment(ref _ipCounter);
        return $"10.{(n >> 16) & 255}.{(n >> 8) & 255}.{n & 255}";
    }

    /// <summary>Direct database access for setup and for checking results.</summary>
    public async Task<T> Db<T>(Func<PharmacyDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();
        return await action(db);
    }

    public Task Db(Func<PharmacyDbContext, Task> action) =>
        Db(async db => { await action(db); return true; });
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    // All API tests share one app + database and run one after another,
    // so tests that compare totals before/after an action stay exact.
    public const string Name = "api";
}

public static class HttpExtensions
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static async Task<JsonElement> ReadJson(this HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(text)
            ? default
            : JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task<T> Read<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Options))!;

    /// <summary>Asserts the status code and shows the body when it doesn't match.</summary>
    public static async Task<HttpResponseMessage> Expect(
        this Task<HttpResponseMessage> request,
        System.Net.HttpStatusCode status)
    {
        var response = await request;

        if (response.StatusCode != status)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Fail(
                $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri} " +
                $"returned {(int)response.StatusCode} instead of {(int)status}: {body}");
        }

        return response;
    }

    public static decimal Dec(this JsonElement e, string name) => e.GetProperty(name).GetDecimal();

    public static int Int(this JsonElement e, string name) => e.GetProperty(name).GetInt32();

    public static string? Str(this JsonElement e, string name) => e.GetProperty(name).GetString();

    public static bool Bool(this JsonElement e, string name) => e.GetProperty(name).GetBoolean();
}
