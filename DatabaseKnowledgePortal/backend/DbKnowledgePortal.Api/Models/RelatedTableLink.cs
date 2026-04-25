namespace DbKnowledgePortal.Api.Models;

public sealed record RelatedTableLink(
    string Schema,
    string Table,
    string RelationshipType,
    ConfidenceLevel Confidence,
    string Reason,
    int ConfidenceScore = 0,
    RelationshipSource Source = RelationshipSource.Heuristic,
    bool IsInferred = false
);
