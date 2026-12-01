using System.Globalization;
using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Hospital.Api.Contracts;
using Hospital.Api.Infrastructure;
using Hospital.Api.Services;
using Hospital.Data;
using Hospital.Messaging;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

// Stable API behaviour regardless of the host OS locale (e.g. a Turkish developer machine):
// fault texts, number and date formatting all use en-US.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("en-US");
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
// Turkish names (ö, ı, ş, ç) stay readable in logs even when stdout is redirected to a file.
Console.OutputEncoding = System.Text.Encoding.UTF8;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o =>
{
    o.SingleLine = true;
    o.TimestampFormat = "HH:mm:ss ";
});

// Render / Railway inject PORT; bind to it when present (local default comes from launchSettings: 5000).
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// ---------- Data layer: EF Core 8 + PostgreSQL (Neon.tech in production) ----------
var connectionString = DatabaseConnectionResolver.Resolve(
    builder.Configuration["DATABASE_URL"],
    builder.Configuration.GetConnectionString("HospitalDb"));
builder.Services.AddHospitalData(connectionString);

// ---------- Messaging layer: Redis Pub/Sub (Upstash in production) ----------
builder.Services.AddHospitalMessaging(
    builder.Configuration["REDIS_URL"] ?? builder.Configuration.GetConnectionString("Redis"));

// ---------- API layer: CoreWCF SOAP 1.1 + WSDL ----------
builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();
builder.Services.AddTransient<HospitalService>();

// The static frontend (Netlify / Cloudflare Pages) calls the SOAP endpoint cross-origin with fetch().
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
    policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

const string SoapPath = "/HospitalService.svc";

var app = builder.Build();

await app.Services.InitializeHospitalDatabaseAsync();

app.UseCors("Frontend");
// Behind a TLS-terminating proxy (Render), make the WSDL advertise https:// addresses.
app.UseMiddleware<WsdlHttpsRewriteMiddleware>(SoapPath);

app.MapGet("/", () => Results.Json(new
{
    service = "Hospital Appointment Service (SENG 315 - Group 1)",
    soapEndpoint = SoapPath,
    wsdl = $"{SoapPath}?wsdl",
    health = "/health",
    status = "/status",
}));

// Liveness probe for the hosting platform: cheap, touches no external dependency.
app.MapGet("/health", () => Results.Json(new { status = "ok", timestamp = DateTime.UtcNow }));

// Dependency status for the UI header: PostgreSQL + Redis connectivity.
app.MapGet("/status", async (IDbContextFactory<HospitalDbContext> dbFactory, DatabaseInfo dbInfo, IServiceProvider services) =>
{
    bool databaseConnected;
    try
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        databaseConnected = await db.Database.CanConnectAsync();
    }
    catch
    {
        databaseConnected = false;
    }

    var redis = services.GetRequiredService<IConnectionMultiplexer>();
    return Results.Json(new
    {
        status = databaseConnected && redis.IsConnected ? "Healthy" : "Degraded",
        database = new { provider = dbInfo.Provider.ToString(), connected = databaseConnected },
        redis = new { connected = redis.IsConnected, channels = new[] { RedisChannels.Confirmed, RedisChannels.Cancelled } },
        timestamp = DateTime.UtcNow,
    });
});

app.UseServiceModel(serviceBuilder =>
{
    serviceBuilder.AddService<HospitalService>(options =>
    {
        options.DebugBehavior.IncludeExceptionDetailInFaults = false;
        // Normally CoreWCF takes base addresses from Kestrel. Hosts without a listening address
        // (the in-memory TestServer used by integration tests) supply one through configuration.
        var baseAddress = app.Configuration["Soap:BaseAddress"];
        if (!string.IsNullOrWhiteSpace(baseAddress)) options.BaseAddresses.Add(new Uri(baseAddress));
    });
    serviceBuilder.AddServiceEndpoint<HospitalService, IHospitalService>(
        new BasicHttpBinding { MaxReceivedMessageSize = 1_048_576, Namespace = ContractNamespaces.Service },
        SoapPath);

    var metadata = app.Services.GetRequiredService<ServiceMetadataBehavior>();
    metadata.HttpGetEnabled = true;
    metadata.HttpsGetEnabled = true;
});

app.Run();

/// <summary>Exposed for WebApplicationFactory-based integration tests.</summary>
public partial class Program;
