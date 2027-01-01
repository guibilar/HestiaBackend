using System.Text.Json.Serialization;
using Hestia.Api;
using Hestia.Api.Backups;
using Hestia.Api.Events;
using Hestia.Platform.Errors;
using Hestia.Platform.Health;
using Hestia.Platform.Hosting;
using Hestia.Platform.Http;
using Hestia.Platform.Modules;
using Hestia.Platform.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

var modules = ModuleLoader.Discover();

builder.Services.ConfigureHttpJsonOptions(options =>
    // Enums by name only: a number would otherwise be accepted as a value that no enum has.
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));

builder.Services.AddReverseProxySupport(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);
// T85: the clock and the one time zone of all modules.
builder.Services.AddSingleton<HestiaDays>();
// T08: the OpenAPI document of the module endpoints (/openapi/v1.json), for the web and Android clients.
builder.Services.AddOpenApi();
// Events (D7): module events in process after commit (Events section).
builder.AddHestiaEvents(modules);

foreach (var module in modules)
{
    module.AddServices(builder.Services, builder.Configuration);
}

// After the modules: the handlers run in the order of their registration, so a module's own handler (for example the
// finance "account mismatch" answer) comes before the platform's, which answers every exception.
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: [HealthTags.Ready]);

// T99: the status files of the backup jobs: a readiness check and System alerts (SystemHealthAlerts).
builder.Services.Configure<BackupsOptions>(builder.Configuration.GetSection(BackupsOptions.SectionName));
builder.Services.AddSingleton<BackupStatusReader>();
if (!string.IsNullOrWhiteSpace(builder.Configuration[$"{BackupsOptions.SectionName}:{nameof(BackupsOptions.StatusPath)}"]))
{
    builder.Services.AddHealthChecks().AddCheck<BackupsHealthCheck>(BackupsHealthCheck.Name, tags: [HealthTags.Ready]);
}

var app = builder.Build();

app.Logger.LogInformation("Modules: {Modules}", string.Join(", ", modules.Select(module => module.Name)));
// Read here, so a wrong time zone stops the host at start.
app.Logger.LogInformation("Time zone: {TimeZone} ({Setting})", app.Services.GetRequiredService<HestiaDays>().TimeZone.Id, HestiaDays.SettingKey);

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    app.Logger.LogInformation("Applying database migrations");
    await HestiaDatabase.MigrateAsync(app.Services);
}

// A module command (for example "import-finance-user") runs in place of the web server.
if (ModuleCommands.Find(app.Services, args) is { } command)
{
    Environment.ExitCode = await ModuleCommands.RunAsync(app.Services, command, args);
    return;
}

// First, so everything after it sees the scheme and the address that the client used.
app.UseForwardedHeaders();
// No NUL characters in the query string or a JSON body: PostgreSQL refuses them, and the request failed with 500.
// Before the module endpoints read the request.
app.UseNulFreeRequests();
app.UseExceptionHandler();
app.UseStatusCodePages();

// Sign-in (the Identity module, D5): every endpoint needs a signed-in user unless it allows anonymous users.
app.UseAuthentication();
app.UseAuthorization();
// After the authorization, so only requests that it lets in count towards a limit (the password tries).
app.UseRateLimiter();

// Liveness: the process answers (no dependencies, so a database outage does not restart the host).
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
// Readiness: the host can serve requests (each module database answers, and the checks that the modules add, for
// example the documents volume). T64: the answer is JSON with the name and status of each check.
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(HealthTags.Ready),
    ResponseWriter = HealthResponse.WriteAsync
}).AllowAnonymous();

foreach (var module in modules)
{
    module.MapEndpoints(app);
}

// Needs a signed-in user, as every endpoint (a session cookie, or the read-only token).
app.MapOpenApi();

app.Run();

// Exposed for WebApplicationFactory in the integration tests.
public partial class Program { }
