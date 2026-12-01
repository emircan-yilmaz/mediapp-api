namespace MediApp.Api.Data;

/// <summary>
/// Rows are never removed: deleted_at marks them, so sync can tell devices about the deletion.
/// Entities with that column register a query filter under this name, which hides marked rows from every query.
/// <c>IgnoreQueryFilters([SoftDelete.Filter])</c> shows them again where needed.
/// </summary>
public static class SoftDelete
{
    public const string Filter = "SoftDelete";
}
