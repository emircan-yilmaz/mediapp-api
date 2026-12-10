using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace MediApp.Scheduling;

public static class ScheduleRuleJson
{
    public static JsonSerializerOptions Options { get; } = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.Converters.Add(new HourMinuteJsonConverter());

        // Clients may put "kind" anywhere, not only first.
        options.AllowOutOfOrderMetadataProperties = true;
        options.TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(RequireKind);
        return options;
    }

    // Without "kind" the serializer throws NotSupportedException, which the API would answer with a 500.
    private static void RequireKind(JsonTypeInfo type)
    {
        if (type.Type == typeof(ScheduleRule))
        {
            type.CreateObject = () => throw new JsonException("A schedule rule needs a \"kind\".");
        }
    }

    public static string Serialize(ScheduleRule rule) => JsonSerializer.Serialize(rule, Options);

    public static ScheduleRule Deserialize(string json) =>
        JsonSerializer.Deserialize<ScheduleRule>(json, Options)
            ?? throw new JsonException("A schedule rule cannot be null.");
}
