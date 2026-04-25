namespace DbKnowledgePortal.Api.Models;

public sealed record TableConnectionSummary(
    int RealRelationshipCount,
    int InferredRelationshipCount,
    int DependencyCount,
    int TotalConnectionScore,
    IReadOnlyList<ConnectedTableInsight> TopConnectedTables
);
