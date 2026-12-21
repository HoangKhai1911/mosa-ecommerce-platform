using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Ecom.Api.Auth;
using Ecom.Api.Catalog;
using Ecom.Api.Common;
using Ecom.Api.Inventory;
using Ecom.Api.Orders;
using Ecom.Api.Payments;
using Ecom.Api.Payments.Gateways;
using Ecom.Infrastructure.Security;
using Ecom.Api.Promotions;
using Ecom.Api.Storefront;
using Ecom.Api.Roles;
using Ecom.Api.Staff;
using Ecom.Api.Tenants;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// `dotnet run --project src/Ecom.Api -- setup`: create database/login, schema, Row-Level Security and seed data, then exit.
if (args.FirstOrDefault() == "setup")
{
    await DbSetup.RunAsync(
        ownerConnectionString: config.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is missing"),
        appConnectionString: config.GetConnectionString("App"),
        adminEmail: config["Seed:AdminEmail"] ?? "",
        adminPassword: config["Seed:AdminPassword"] ?? "",
        hashPassword: new PasswordService().Hash,
        log: Console.WriteLine);
    return;
}

// ---- Configuration checks: fail fast instead of running insecurely ----
var jwt = config.GetSection("Jwt").Get<JwtSettings>() ?? new JwtSettings();
if (jwt.Secret.Length < 32) throw new InvalidOperationException("Jwt:Secret must be set and at least 32 characters long");
if (!builder.Environment.IsDevelopment() && jwt.Secret.StartsWith("dev-only", StringComparison.Ordinal))
    throw new InvalidOperationException("Jwt:Secret still has the development value");

// ---- Data access ----
// Runtime uses the least-privilege SQL login when ConnectionStrings:App is set; otherwise falls back to DefaultConnection.
var appConnection = config.GetConnectionString("App");
if (string.IsNullOrWhiteSpace(appConnection))
{
    appConnection = config.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is missing");
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("ConnectionStrings:App (least-privilege login) is required outside Development");
    Console.WriteLine("WARNING: running with DefaultConnection (owner). Row-Level Security and the append-only audit log are NOT enforced for this login.");
}
builder.Services.AddDbContextFactory<EcomDbContext>(o =>
    o.UseSqlServer(appConnection).AddInterceptors(new TenantSessionInterceptor()));
builder.Services.AddSingleton<ITenantDb, TenantDb>();

// ---- Application services ----
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<IJwtTokenService, JwtTokenService>();
builder.Services.AddSingleton<IPasswordService, PasswordService>();
if (!string.IsNullOrWhiteSpace(config["Mail:Host"]))
    builder.Services.AddSingleton<IMailer, SmtpMailer>(); // real email: set Mail:Host, Mail:Port, Mail:User, Mail:Password, Mail:From
else
    builder.Services.AddSingleton<IMailer, DevMailer>();
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<SessionsService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<Ecom.Api.Auth.AccountService>();
builder.Services.AddScoped<TenantsService>();
builder.Services.AddScoped<RolesService>();
builder.Services.AddScoped<StaffService>();
// ---- Phase 2: commerce core ----
builder.Services.AddScoped<StoreResolver>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<WarehousesService>();
builder.Services.AddScoped<Ecom.Api.Branches.BranchesService>();
builder.Services.AddScoped<Ecom.Api.Data.DataService>();
builder.Services.AddScoped<Ecom.Api.Billing.BillingService>();
builder.Services.AddScoped<Ecom.Api.Kyb.KybService>();
builder.Services.AddScoped<Ecom.Api.Onboarding.OnboardingService>();
builder.Services.AddScoped<Ecom.Api.Market.MarketService>();
builder.Services.AddScoped<Ecom.Api.Catalog.ProductImagesService>();
builder.Services.AddScoped<Ecom.Api.Market.ShopperService>();
builder.Services.AddScoped<Ecom.Api.Orders.OrderNotifier>();
builder.Services.AddSingleton<Ecom.Api.Storage.IFileStore, Ecom.Api.Storage.LocalFileStore>();
builder.Services.AddScoped<PromotionsService>();
builder.Services.AddScoped<Ecom.Api.Reports.ReportsService>();
builder.Services.AddScoped<StorefrontService>();
builder.Services.AddScoped<CustomersService>();
builder.Services.AddScoped<CartService>();
builder.Services.AddScoped<CheckoutService>();
builder.Services.AddScoped<OrdersService>();
builder.Services.AddScoped<Ecom.Api.Loyalty.LoyaltyService>();
builder.Services.AddScoped<Ecom.Api.Delivery.DeliveryService>();
builder.Services.AddScoped<Ecom.Api.Care.ComplaintsService>();
builder.Services.AddScoped<Ecom.Api.Reviews.ReviewsService>();
builder.Services.AddScoped<Ecom.Api.Changes.ChangesService>();
builder.Services.Configure<Ecom.Api.Ai.AiOptions>(config.GetSection("Ai"));
// Ai:Provider = "anthropic" (default) or "gemini".
if (string.Equals(config["Ai:Provider"], "gemini", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<Ecom.Api.Ai.ILlmClient, Ecom.Api.Ai.GeminiClient>();
else
    builder.Services.AddSingleton<Ecom.Api.Ai.ILlmClient, Ecom.Api.Ai.AnthropicClient>();
builder.Services.AddSingleton<Ecom.Api.Ai.DraftOrderStore>();      // draft orders live in memory for a few minutes
builder.Services.AddScoped<Ecom.Api.Ai.AssistantTools>();
builder.Services.AddScoped<Ecom.Api.Ai.ChatService>();
builder.Services.AddHostedService<ReservationExpiryService>();
// ---- Phase 2B: payments (MoMo, VNPay). Each tenant brings its own merchant credentials. ----
builder.Services.Configure<PaymentsOptions>(config.GetSection("Payments"));
builder.Services.Configure<GatewayUrls>(config.GetSection("Payments:Urls"));
builder.Services.AddHttpClient();
builder.Services.AddSingleton<IPaymentGateway, VnPayGateway>();
builder.Services.AddSingleton<IPaymentGateway, MomoGateway>();
builder.Services.AddSingleton<IGatewayRegistry, GatewayRegistry>();
builder.Services.AddScoped<PaymentsService>();
builder.Services.AddScoped<RefundsService>();
var secretsKey = config["Security:SecretsKey"];
if (string.IsNullOrWhiteSpace(secretsKey))
{
    if (!builder.Environment.IsDevelopment()) throw new InvalidOperationException("Security:SecretsKey (base64 of 32 random bytes) is required outside Development");
    secretsKey = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("dev-only-secrets-key")));
    Console.WriteLine("WARNING: using the built-in development SecretsKey; payment secrets are NOT safely encrypted.");
}
builder.Services.AddSingleton<ISecretProtector>(new AesGcmSecretProtector(AesGcmSecretProtector.ParseKey(secretsKey)));

// ---- Authentication: secure by default. Anything without [AllowAnonymous] requires a valid token. ----
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false; // keep claim names exactly as issued: sub, utype, tid
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = jwt.Issuer,
            ValidateAudience = true, ValidAudience = jwt.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Secret)),
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });
builder.Services.AddAuthorization(o =>
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

// ---- Rate limiting (per client IP) ----
static RateLimitPartition<string> PerIp(HttpContext ctx, int permits) =>
    RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1) });

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx => PerIp(ctx, 120));
    o.AddPolicy("register", ctx => PerIp(ctx, 5));
    o.AddPolicy("login", ctx => PerIp(ctx, 10));
    o.AddPolicy("forgot", ctx => PerIp(ctx, 10));
    o.AddPolicy("refresh", ctx => PerIp(ctx, 20));
    o.AddPolicy("accept-invite", ctx => PerIp(ctx, 10));
    o.AddPolicy("chat", ctx => PerIp(ctx, 30));
    o.AddPolicy("review", ctx => PerIp(ctx, 10));
});

// Behind a reverse proxy (Caddy/nginx in the same private network) set Proxy:TrustForwardedHeaders=true so client IPs
// (rate limiting) and the https scheme are read from X-Forwarded-*. Only enable it when the API is NOT reachable directly.
var trustProxy = config.GetValue<bool>("Proxy:TrustForwardedHeaders");
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    if (trustProxy) { o.KnownNetworks.Clear(); o.KnownProxies.Clear(); }
});

var origins = config.GetSection("Cors:Origins").Get<string[]>() ?? Array.Empty<string>();
if (!builder.Environment.IsDevelopment() && origins.Length == 0)
    throw new InvalidOperationException("Cors:Origins must list the web origin(s) outside Development");
builder.Services.AddCors(o => o.AddPolicy("web", p =>
    p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
    o.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow; // reject unknown fields
}).ConfigureApiBehaviorOptions(o =>
{
    // Same 400 body as the default, but without CLR type names or internal parameter names in the messages.
    o.InvalidModelStateResponseFactory = FriendlyValidation.Response;
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseMiddleware<ErrorHandlingMiddleware>();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
    await next();
});
app.UseCors("web");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();
