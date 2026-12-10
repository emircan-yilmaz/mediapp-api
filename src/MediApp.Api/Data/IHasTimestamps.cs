using NodaTime;

namespace MediApp.Api.Data;

// Filled in by TimestampInterceptor.
public interface IHasTimestamps
{
    Instant CreatedAt { get; set; }
    Instant UpdatedAt { get; set; }
}
