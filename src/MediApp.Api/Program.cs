using MediApp.Api.Common;
using MediApp.Api.Data;
using MediApp.Api.Features.Appointments;
using MediApp.Api.Features.Auth;
using MediApp.Api.Features.Calendar;
using MediApp.Api.Features.Doses;
using MediApp.Api.Features.Profiles;
using MediApp.Api.Features.Sync;
using MediApp.Scheduling;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using NodaTime;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Production has no .env; the same names come as environment variables.
if (builder.Environment.IsDevelopment())
{
    builder.Configuration.AddDotEnvFile(builder.Environment.ContentRootPath);
}

// Controllers read the first JSON options, the OpenAPI document the second.
builder.Services.AddControllers().AddJsonOptions(options => ScheduleRuleJson.Configure(options.JsonSerializerOptions));
builder.Services.ConfigureHttpJsonOptions(options => ScheduleRuleJson.Configure(options.SerializerOptions));
builder.Services.AddApiDocumentation();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton<IClock>(SystemClock.Instance);
builder.Services.AddDatabase();
builder.Services.AddAuth();
builder.Services.AddScoped<ProfileAccessService>();
builder.Services.AddScoped<DoseHistoryService>();
builder.Services.AddScoped<DoseRecordingService>();
builder.Services.AddScoped<CalendarService>();
builder.Services.AddScoped<AppointmentSeriesService>();
builder.Services.AddScoped<SyncService>();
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
