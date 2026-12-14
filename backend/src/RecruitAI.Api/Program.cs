using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using RecruitAI.Api.Data;
using RecruitAI.Api.Endpoints;
using RecruitAI.Api.Seed;
using RecruitAI.Api.Services;

var builder = WebApplication.CreateBuilder(args);

var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(port))
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// ---------- Storage: MongoDB Atlas if configured, otherwise in-memory ----------
var useMongo = !string.IsNullOrWhiteSpace(builder.Configuration["MONGODB_URI"]);
if (useMongo)
{
    builder.Services.AddSingleton<MongoStore>();
    builder.Services.AddSingleton<IJobStore>(sp => sp.GetRequiredService<MongoStore>());
    builder.Services.AddSingleton<ICandidateStore>(sp => sp.GetRequiredService<MongoStore>());
}
else
{
    builder.Services.AddSingleton<InMemoryStore>();
    builder.Services.AddSingleton<IJobStore>(sp => sp.GetRequiredService<InMemoryStore>());
    builder.Services.AddSingleton<ICandidateStore>(sp => sp.GetRequiredService<InMemoryStore>());
}

builder.Services.AddHttpClient<IAiService, GeminiAiService>(c => c.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddScoped<RecruitmentService>();
builder.Services.AddProblemDetails();
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = 11 * 1024 * 1024);

var allowedOrigins = (builder.Configuration["ALLOWED_ORIGINS"]
        ?? "https://sumitnikam3.github.io,http://localhost:4200")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(allowedOrigins)
    .WithMethods("GET", "POST", "DELETE")
    .WithHeaders("Content-Type")));

// Protect the free AI quota and the free database.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("ai", ctx => RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 8, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("write", ctx => RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

// Turn known exceptions into clean JSON errors: { "error": "..." }.
app.UseExceptionHandler(errorApp => errorApp.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, message) = ex switch
    {
        ValidationException or InvalidResumeException => (StatusCodes.Status400BadRequest, ex.Message),
        NotFoundException => (StatusCodes.Status404NotFound, ex.Message),
        AiUnavailableException => (StatusCodes.Status503ServiceUnavailable, ex.Message),
        BadHttpRequestException => (StatusCodes.Status400BadRequest, "Invalid request."),
        _ => (StatusCodes.Status500InternalServerError, "Something went wrong. Please try again.")
    };
    if (status == 500)
        ctx.RequestServices.GetRequiredService<ILogger<Program>>().LogError(ex, "Unhandled error");
    ctx.Response.StatusCode = status;
    await ctx.Response.WriteAsJsonAsync(new { error = message });
}));

app.UseCors();
app.UseRateLimiter();

app.MapGet("/", () => Results.Ok(new { name = "AI Recruitment Assistant API", status = "running" }));
app.MapGet("/health", () => Results.Ok(new { status = "healthy", storage = useMongo ? "mongodb" : "in-memory" }));
app.MapJobEndpoints();

// Indexes + demo data. Failures are logged, not fatal, so the API still starts.
using (var scope = app.Services.CreateScope())
{
    try
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        if (useMongo)
            await scope.ServiceProvider.GetRequiredService<MongoStore>().EnsureIndexesAsync(cts.Token);
        await SampleData.EnsureAsync(scope.ServiceProvider.GetRequiredService<IJobStore>(),
            scope.ServiceProvider.GetRequiredService<ICandidateStore>(), cts.Token);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Startup initialization failed.");
    }
}

app.Run();

static string ClientIp(HttpContext ctx)
{
    var forwarded = ctx.Request.Headers["X-Forwarded-For"].ToString();
    return !string.IsNullOrEmpty(forwarded)
        ? forwarded.Split(',')[0].Trim()
        : ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}

public partial class Program;
