using NodaTime;

namespace MediApp.Api.Data;

// Filled in by TimestampInterceptor unless the code sets them.
public interface IHasTimestamps
{
    Instant CreatedAt { get; set; }
    Instant UpdatedAt { get; set; }
}
