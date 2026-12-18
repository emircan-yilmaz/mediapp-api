using System.Text.Json.Serialization;

namespace MediApp.Api.Common;

// The built-in converter also accepts numbers, even ones the enum doesn't have.
public sealed class EnumNameConverter<T>() : JsonStringEnumConverter<T>(namingPolicy: null, allowIntegerValues: false)
    where T : struct, Enum;
