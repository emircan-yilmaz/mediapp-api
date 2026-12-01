using NodaTime;

namespace MediApp.Api.Data;

/// <summary>Rows whose created_at and updated_at are filled in by <see cref="TimestampInterceptor"/>.</summary>
public interface IHasTimestamps
{
    Instant CreatedAt { get; set; }
    Instant UpdatedAt { get; set; }
}
