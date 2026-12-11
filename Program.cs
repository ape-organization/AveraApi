using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using PharmacyAPI.Data;
using PharmacyAPI.Filters;
using PharmacyAPI.Models.Authentication;
using PharmacyAPI.Services;
using PharmacyAPI.Services.Forecasting;
using PharmacyAPI.Services.Interfaces;
using Prometheus;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

// Controllers
builder.Services.AddControllers(opt =>
    {
        // Strip cost prices from product responses for anonymous callers.
        opt.Filters.Add<HideCostPriceFilter>();
    })
    .AddJsonOptions(opt => opt.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles);

// EF Core
// Pooled: reuses DbContext instances across requests instead of
// constructing a new one (and its internal services) every time.
builder.Services.AddDbContextPool<PharmacyDbContext>(opt =>
    opt.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// Identity
builder.Services.AddIdentity<ApplicationUser, ApplicationRole>(opt =>
{
    opt.Password.RequireUppercase = false;
})
.AddEntityFrameworkStores<PharmacyDbContext>()
.AddDefaultTokenProviders();

// JWT service
builder.Services.AddScoped<JwtHandler>();


// Catalog read cache: singleton so it is shared by all requests.
builder.Services.AddSingleton<ICatalogCache, CatalogCache>();

// Application services (interfaces live in Services/Interfaces)
builder.Services.AddScoped<IImageService, ImageService>();
builder.Services.AddScoped<IWebsiteVisitService, WebsiteVisitService>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<ISubCategoryService, SubCategoryService>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<ISliderService, SliderService>();
builder.Services.AddScoped<IClientService, ClientService>();
builder.Services.AddScoped<IBrandService, BrandService>();
builder.Services.AddScoped<IStockService, StockService>();
builder.Services.AddScoped<IInventoryAnalyticsService, InventoryAnalyticsService>();
builder.Services.AddScoped<IExpenseService, ExpenseService>();
builder.Services.AddScoped<IFinanceService, FinanceService>();

// Business time zone (month boundaries for dashboard and reports).
builder.Services.AddSingleton<BusinessClock>();
builder.Services.Configure<InventoryAnalyticsOptions>(
    builder.Configuration.GetSection("InventoryAnalytics"));

// Typed HttpClients
builder.Services.AddHttpClient<IEmailService, EmailService>();
builder.Services.AddHttpClient<ISmsIntegrationService, SmsIntegrationService>();

// Shared by the OTP store and the SMS cost cache.
builder.Services.AddMemoryCache();

// Unhandled exceptions are logged and answered with a generic message
// instead of leaking exception details to the client.
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

// Per-IP limits on the abusable public endpoints (OTP, orders, ...).
builder.Services.AddAppRateLimiting();

// The API runs behind a reverse proxy: take the client IP from
// X-Forwarded-For so rate limits apply per visitor, not to the proxy.
builder.Services.Configure<ForwardedHeadersOptions>(opt =>
{
    opt.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    opt.KnownIPNetworks.Clear();
    opt.KnownProxies.Clear();
});

// Compress JSON responses (product lists shrink several times over the wire).
builder.Services.AddResponseCompression(opt =>
{
    opt.EnableForHttps = true;
    opt.Providers.Add<BrotliCompressionProvider>();
    opt.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(opt =>
    opt.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(opt =>
    opt.Level = CompressionLevel.Fastest);

// Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();


// CORS
builder.Services.AddCors(opt =>
{
    opt.AddPolicy("AllowCors", b =>
    {
        b
         .WithOrigins(
                "http://localhost:5000",
                "http://localhost:5555",
                "https://adminpinkyauradev.ape-org.com",
                "https://e-commercedev.ape-org.com",
                "https://avera.ape-org.com",
                "https://adminavera.ape-org.com",
                "https://averapreprod.ape-org.com",
                "https://averapreprodadmin.ape-org.com",
            
            )
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials();
    });
});




// JWT Authentication
var jwtSecurityKey = builder.Configuration["JWTSettings:securityKey"]
    ?? throw new InvalidOperationException("JWTSettings:securityKey is not configured.");
var key = Encoding.UTF8.GetBytes(jwtSecurityKey);
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["JWTSettings:validIssuer"],
        ValidAudience = builder.Configuration["JWTSettings:validAudience"],
        IssuerSigningKey = new SymmetricSecurityKey(key),
        ClockSkew = TimeSpan.Zero
    };

    // ILogger instead of Console.WriteLine: console writes are synchronous
    // and serialized, and the success message ran on every authenticated request.
    options.Events = new JwtBearerEvents
    {
        OnAuthenticationFailed = context =>
        {
            context.HttpContext.RequestServices
                .GetRequiredService<ILogger<Program>>()
                .LogWarning("AUTH FAILED: {Message}", context.Exception.Message);
            return Task.CompletedTask;
        },
        OnChallenge = context =>
        {
            if (!string.IsNullOrEmpty(context.Error))
            {
                context.HttpContext.RequestServices
                    .GetRequiredService<ILogger<Program>>()
                    .LogWarning("ON CHALLENGE ERROR: {Error}", context.Error);
            }
            return Task.CompletedTask;
        }
    };
});

// Global fallback authorization (all API endpoints require JWT by default)
//builder.Services.AddAuthorization(opt =>
//{
//    opt.FallbackPolicy = new AuthorizationPolicyBuilder()
//        .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
//        .RequireAuthenticatedUser()
//        .Build();
//});
builder.Services.AddAuthorization();

var app = builder.Build();

// Apply pending EF migrations on startup.
using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    try
    {
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();

        await db.Database.MigrateAsync();

        logger.LogInformation("Database migrations applied successfully.");
    }
    catch (Exception ex)
    {
        logger.LogCritical(ex, "Database migration failed.");
        throw;
    }
}

app.UseForwardedHeaders();

app.UseExceptionHandler();

app.UseResponseCompression();

app.UseSwagger();
app.UseSwaggerUI();
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

// Uploaded images get a new GUID file name on every upload/replace,
// so a URL's content never changes and browsers can cache it long-term.
// PhysicalFileProvider throws if the folder is missing (e.g. a fresh dev machine).
const string UploadsRoot = "/var/www/uploads";
Directory.CreateDirectory(UploadsRoot);

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(UploadsRoot),
    RequestPath = "/uploads",
    OnPrepareResponse = ctx =>
        ctx.Context.Response.Headers.CacheControl =
            "public, max-age=31536000, immutable"
});

app.UseCors("AllowCors");

app.UseAuthentication();

app.UseAuthorization();

app.UseRateLimiter();

app.UseHttpMetrics();

app.MapControllers();

app.MapMetrics();


app.Run();

// Lets the integration tests (tests/PharmacyAPI.Tests) host the app
// with WebApplicationFactory<Program>.
public partial class Program;
