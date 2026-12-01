using Microsoft.EntityFrameworkCore;

namespace MediApp.Api.Data;

public static class DatabaseSetup
{
    public static IServiceCollection AddDatabase(this IServiceCollection services)
    {
        services.AddSingleton<TimestampInterceptor>();
        services.AddDbContext<AppDbContext>((provider, options) =>
        {
            var connectionString = provider.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                ?? throw new InvalidOperationException(
                    "Connection string 'Default' is not configured. For local development, run scripts/dev-setup.sh.");

            options
                .UseNpgsql(connectionString, npgsql => npgsql.UseNodaTime())
                .UseSnakeCaseNamingConvention()
                .AddInterceptors(provider.GetRequiredService<TimestampInterceptor>());
        });

        return services;
    }
}
