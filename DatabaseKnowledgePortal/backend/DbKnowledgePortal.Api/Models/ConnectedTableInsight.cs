namespace DbKnowledgePortal.Api.Models;

public sealed record ConnectedTableInsight(
    string Schema,
    string Table,
    string RelationshipType,
    RelationshipSource Source,
    ConfidenceLevel Confidence,
    int ConfidenceScore,
    bool IsInferred,
    string Reason
);
