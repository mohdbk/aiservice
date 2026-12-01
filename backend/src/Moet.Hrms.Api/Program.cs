using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Moet.Hrms.Api.Endpoints;
using Moet.Hrms.Api.Hosting;
using Moet.Hrms.Application;
using Moet.Hrms.Infrastructure;

// "--pdf-check <file>": prints a sample Arabic letter (CI runs it inside the container image to check the browser and fonts).
if (args.Length >= 2 && args[0] == "--pdf-check")
{
    await using var renderer = new PlaywrightPdfRenderer(Microsoft.Extensions.Logging.Abstractions.NullLogger<PlaywrightPdfRenderer>.Instance);
    var sample = Moet.Hrms.Application.Common.PortalMailer.Wrap(Moet.Hrms.Application.Common.PortalMailer.Paragraphs(
        "# عرض عمل\n\nالسيدة سارة أحمد المحترمة،\n\nيسرنا أن نقدم لك عرض العمل لوظيفة محلل بيانات اقتصادية في وزارة الاقتصاد والسياحة، براتب شهري 25,000 درهم (Monthly salary AED 25,000).\n\nمع خالص التحية،\nفريق التوظيف", "", ""), "", true);
    File.WriteAllBytes(args[1], await renderer.LetterAsync("MoET | Offer Letter", sample, true, null));
    Console.WriteLine("PDF written: " + new FileInfo(args[1]).Length + " bytes");
    return;
}

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;
builder.AddTelemetry("moet-hrms", Moet.Hrms.Infrastructure.AppMetrics.MeterName, "Microsoft.Agents.AI", "Experimental.Microsoft.Extensions.AI");

builder.Services.AddApplication();
builder.Services.AddBackofficeApplication();
builder.Services.AddInfrastructure(cfg, runWorkers: cfg["RUN_WORKERS"] != "0");
builder.Services.AddHttpClient(AgentProxy.Client, c => c.Timeout = TimeSpan.FromMinutes(10));
// The recruitment assistant runs inside this process (see EmbeddedAgent).
builder.Services.AddSingleton<InProcessBackoffice>();
builder.Services.AddSingleton<EmbeddedAgent>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<EmbeddedAgent>());
builder.Services.ConfigureHttpJsonOptions(o => Json.Configure(o.SerializerOptions));
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "moet_backoffice";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = cfg["COOKIE_SECURE"] == "0" ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromHours(double.TryParse(cfg["SESSION_HOURS"], out var h) ? h : 8);
    o.SlidingExpiration = true;
    o.Events = StaffCookie.Events();
});
builder.Services.AddAuthorization(o => StaffPolicies.Add(o));
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("sign-in", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("assistant", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.User.Identity?.Name ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

// The assistant's calls to the backoffice API go through this pipeline in memory (InProcessBackoffice), so it is
// captured here, with routing right after it.
app.Use(next => { app.Services.GetRequiredService<InProcessBackoffice>().Pipeline = next; return next; });
if (cfg["TRUST_PROXY"] == "1") app.UseForwardedHeaders();
// Optional limits for a backoffice the portal reaches from the DMZ (PORTAL_ONLY_PORTS, PORTAL_API_ALLOWED_IPS).
app.UseMiddleware<PortalAccess>();
// The built backoffice, when it is in wwwroot (IIS: one site for the staff app and its API).
var backofficeSite = BackofficeSite.Folder(app.Environment);
if (backofficeSite != null) BackofficeSite.UseFiles(app, backofficeSite);
app.UseRouting();

app.UseMiddleware<SecurityHeaders>();
// Outside the error envelope, so it records the final result of every action, refusals included.
app.UseMiddleware<ActionAudit>();
app.UseMiddleware<ErrorEnvelope>();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.UseMiddleware<BackofficeCsrf>();

// The version of the running build (wwwroot/version.json, written by the staff app's build), for checking a deployment.
var build = AppBuild.Read(Path.Combine(backofficeSite ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), "version.json"));
app.MapGet("/healthz", () => Results.Ok(new { ok = true, version = build.Version, commit = build.Commit }));
PortalEndpoints.Map(app);
BackofficeEndpoints.Map(app);
AgentProxy.MapInternal(app);
app.MapFallback(ctx => BackofficeSite.Fallback(ctx, backofficeSite));

if (cfg["MIGRATE_ON_START"] != "0")
    await Moet.Hrms.Infrastructure.DependencyInjection.PrepareDatabaseAsync(app.Services, cfg, app.Logger);

app.Run();

public partial class Program;

/// <summary>Version and commit of the running build, from version.json; "dev" when it was not built that way.</summary>
sealed record AppBuild(string Version, string Commit)
{
    public static AppBuild Read(string path)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var r = doc.RootElement;
            return new(r.TryGetProperty("version", out var v) ? v.GetString() ?? "dev" : "dev",
                       r.TryGetProperty("commit", out var c) ? c.GetString() ?? "" : "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return new("dev", ""); }
    }
}
