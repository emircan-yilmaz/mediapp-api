using MediApp.Api.Common;
using MediApp.Api.Data;
using MediApp.Api.Features.Auth;
using MediApp.Api.Features.Doses;
using MediApp.Api.Features.Profiles;
using MediApp.Scheduling;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using NodaTime;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Local secrets (connection string, JWT signing key) come from .env at the repository root. Production has no .env
// and passes the same names as environment variables.
if (builder.Environment.IsDevelopment())
{
    builder.Configuration.AddDotEnvFile(builder.Environment.ContentRootPath);
}

// Schedule rules travel in their shared JSON form; the OpenAPI document reads the second set of options.
builder.Services.AddControllers().AddJsonOptions(options => ScheduleRuleJson.Configure(options.JsonSerializerOptions));
builder.Services.ConfigureHttpJsonOptions(options => ScheduleRuleJson.Configure(options.SerializerOptions));
builder.Services.AddApiDocumentation();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton<IClock>(SystemClock.Instance);
builder.Services.AddDatabase();
builder.Services.AddAuth();
builder.Services.AddScoped<ProfileAccess>();
builder.Services.AddScoped<DoseLedger>();
builder.Services.AddScoped<DoseRecorder>();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database", tags: ["ready"]);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHealthChecks("/healthz", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/readyz", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

app.Run();
