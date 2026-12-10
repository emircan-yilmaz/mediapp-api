using System.Text.Json;

namespace MediApp.Scheduling;

public static class ScheduleRuleJson
{
    public static JsonSerializerOptions Options { get; } = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.Converters.Add(new HourMinuteJsonConverter());

        // Clients may put "kind" anywhere, not only first.
        options.AllowOutOfOrderMetadataProperties = true;
        return options;
    }

    public static string Serialize(ScheduleRule rule) => JsonSerializer.Serialize(rule, Options);

    public static ScheduleRule Deserialize(string json) =>
        JsonSerializer.Deserialize<ScheduleRule>(json, Options)
            ?? throw new JsonException("A schedule rule cannot be null.");
}
