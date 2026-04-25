namespace DbKnowledgePortal.Api.Models;

public sealed record DashboardOverview(
    int Tables,
    int Columns,
    int Views,
    int StoredProcedures,
    IReadOnlyList<DatabaseObjectSummary> RecentlyViewed,
    IReadOnlyList<DatabaseObjectSummary> TopConnectedTables
);
