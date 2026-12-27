namespace Dishpatch.Data;

/// <summary>
/// The five roles of db/setup.sql. The names are fixed, not settings: the migrations grant rights
/// to them, and a migration must do the same everywhere.
/// </summary>
public static class DatabaseRoles
{
    public const string Owner = "dishpatch_owner";
    public const string Api = "dishpatch_api";
    public const string Kitchen = "dishpatch_kitchen";
    public const string Dispatch = "dishpatch_dispatch";

    /// <summary>Only reads, and only the columns that the sales report needs.</summary>
    public const string Report = "dishpatch_report";
}
