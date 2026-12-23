using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using ZolKan.Api;
using ZolKan.Core;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<ZolKanDb>(o => o.UseNpgsql(
    builder.Configuration.GetConnectionString("Db") ?? throw new InvalidOperationException("Set ConnectionStrings__Db."),
    npgsql => npgsql.MigrationsAssembly("ZolKan.Api")));
builder.Services.AddProblemDetails();
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // Cloud Run appends the caller's address last, and only the last entry is trusted (ForwardLimit is 1).
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("per-ip", PerIp(300));
    o.AddPolicy("create", PerIp(20));
    o.AddPolicy("photos", PerIp(3000)); // one search can show 20

    static Func<HttpContext, RateLimitPartition<string>> PerIp(int perMinute) => context =>
        RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new() { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1) });
});

var photoSites = string.Join(' ', PhotoSites.Hosts.Select(h => "https://" + h));

var app = builder.Build();
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use((context, next) =>
{
    var headers = context.Response.Headers;
    headers.ContentSecurityPolicy = $"default-src 'self'; img-src 'self' {photoSites}; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "no-referrer"; // a basket's address is what grants access to it
    return next();
});
// The built web app is served from wwwroot, so there is one origin and no CORS to configure.
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();

var api = app.MapGroup("/api").RequireRateLimiting("per-ip");
api.MapCatalog();
api.MapBaskets();
api.MapFallback(() => Results.NotFound());
app.MapPhotos();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
