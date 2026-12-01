using System.Text.Json;
using System.Text.Json.Serialization;
using NodaTime;
using NodaTime.Text;

namespace MediApp.Scheduling;

/// <summary>Reads and writes times of day as "HH:mm", the form schedule rules use.</summary>
public sealed class HourMinuteJsonConverter : JsonConverter<LocalTime>
{
    private static readonly LocalTimePattern Pattern = LocalTimePattern.CreateWithInvariantCulture("HH:mm");

    public override LocalTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        var result = Pattern.Parse(text ?? "");
        return result.Success
            ? result.Value
            : throw new JsonException($"'{text}' is not a time of day in HH:mm form.");
    }

    public override void Write(Utf8JsonWriter writer, LocalTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Pattern.Format(value));
}
