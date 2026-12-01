using System.ComponentModel.DataAnnotations;
using NodaTime;

namespace MediApp.Api.Common;

/// <summary>Accepts IANA time zone ids such as "Europe/Istanbul".</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class IanaTimeZoneAttribute() : ValidationAttribute("{0} must be an IANA time zone such as Europe/Istanbul.")
{
    public override bool IsValid(object? value) =>
        value is null || (value is string id && DateTimeZoneProviders.Tzdb.GetZoneOrNull(id) is not null);
}
