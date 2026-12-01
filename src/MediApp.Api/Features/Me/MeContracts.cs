namespace MediApp.Api.Features.Me;

public sealed record MeResponse(Guid Id, string Email, ProfileResponse Profile);

public sealed record ProfileResponse(Guid Id, string DisplayName, string TimeZone);
