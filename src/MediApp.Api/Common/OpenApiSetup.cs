using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using NodaTime;

namespace MediApp.Api.Common;

public static class OpenApiSetup
{
    private const string BearerScheme = "Bearer";

    public static IServiceCollection AddApiDocumentation(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = "MediApp API",
                    Version = "v1",
                    Description = "Medication reminders and dose tracking.",
                };

                // Apidog adds its own slash, so a trailing one here would make //v1/...
                foreach (var server in document.Servers ?? [])
                {
                    server.Url = server.Url?.TrimEnd('/');
                }

                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[BearerScheme] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    Description = "The access token returned by register, login or refresh.",
                };
                return Task.CompletedTask;
            });

            // The generator drops the item schema for types with their own JSON converter.
            options.AddSchemaTransformer((schema, context, _) =>
            {
                if (context.JsonTypeInfo.Type == typeof(LocalTime))
                {
                    var timeOfDay = TimeOfDay();
                    schema.Type = timeOfDay.Type;
                    schema.Pattern = timeOfDay.Pattern;
                    schema.Examples = timeOfDay.Examples;
                    schema.Format = null;
                    schema.Properties?.Clear();
                }
                else if (context.JsonTypeInfo.ElementType == typeof(LocalTime))
                {
                    schema.Items = TimeOfDay();
                }

                return Task.CompletedTask;
            });

            options.AddOperationTransformer((operation, context, _) =>
            {
                var metadata = context.Description.ActionDescriptor.EndpointMetadata;
                if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
                {
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(BearerScheme, context.Document)] = [],
                    });
                }

                return Task.CompletedTask;
            });
        });

    private static OpenApiSchema TimeOfDay() => new()
    {
        Type = JsonSchemaType.String,
        Pattern = "^([01][0-9]|2[0-3]):[0-5][0-9]$",
        Examples = [JsonValue.Create("08:00")!],
    };
}
