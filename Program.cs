using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using PharmacyAPI.Data;
using PharmacyAPI.Models.Authentication;
using PharmacyAPI.Services;
using Prometheus;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

// Controllers
builder.Services.AddControllers()
    .AddJsonOptions(opt => opt.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles);

// EF Core
// Pooled: reuses DbContext instances across requests instead of
// constructing a new one (and its internal services) every time.
builder.Services.AddDbContextPool<PharmacyDbContext>(opt =>
    opt.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));
// EF Core
//builder.Services.AddDbContext<PharmacyDbContext>(opt =>
//    opt.UseSqlServer(
//        builder.Configuration.GetConnectionString("DefaultConnection"),
//        sqlOptions =>
//        {
//            sqlOptions.EnableRetryOnFailure(
//                maxRetryCount: 5,
//                maxRetryDelay: TimeSpan.FromSeconds(10),
//                errorNumbersToAdd: null);
//        }));

// Identity
builder.Services.AddIdentity<ApplicationUser, ApplicationRole>(opt =>
{
    opt.Password.RequireUppercase = false;
})
.AddEntityFrameworkStores<PharmacyDbContext>()
.AddDefaultTokenProviders();

// JWT service
builder.Services.AddScoped<JwtHandler>();


//all services 
builder.Services.AddScoped<ImageService>();
builder.Services.AddScoped<WebsiteVisitService>();
builder.Services.AddScoped<IProductService,ProductService>();
builder.Services.AddScoped<ICategoryService,CategoryService>();
builder.Services.AddScoped<ISubCategoryService, SubCategoryService>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<ISliderService, SliderService>();
builder.Services.AddScoped<IClientService, ClientService>();
builder.Services.AddScoped<  IBrandService, BrandService>();
builder.Services.AddHttpClient<IEmailService, EmailService>();

//http request
builder.Services.AddMemoryCache();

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

builder.Services.AddHttpClient<SmsIntegrationService>();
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
                "https://adminavera.ape-org.com"
            )
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials();
    });
});




// JWT Authentication
var key = Encoding.UTF8.GetBytes(builder.Configuration["JWTSettings:securityKey"]);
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
// this fro auto migration
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;

    try
    {
        var db = services.GetRequiredService<PharmacyDbContext>();

        await db.Database.MigrateAsync();

        Console.WriteLine("Database migrations applied successfully.");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Database migration failed: {ex.Message}");
        throw;
    }
}

app.UseResponseCompression();

app.UseSwagger();
app.UseSwaggerUI();
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

// Uploaded images get a new GUID file name on every upload/replace,
// so a URL's content never changes and browsers can cache it long-term.
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider("/var/www/uploads"),
    RequestPath = "/uploads",
    OnPrepareResponse = ctx =>
        ctx.Context.Response.Headers.CacheControl =
            "public, max-age=31536000, immutable"
});

app.UseCors("AllowCors");

app.UseAuthentication();

app.UseAuthorization();

app.UseHttpMetrics();

app.MapControllers();

app.MapMetrics();


app.Run();
