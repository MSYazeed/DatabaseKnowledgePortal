namespace DbKnowledgePortal.Api.Models;

public sealed record InferredRelationship(
    string SourceSchema,
    string SourceTable,
    string SourceColumn,
    string TargetSchema,
    string TargetTable,
    string TargetColumn,
    ConfidenceLevel Confidence,
    string Reason,
    int ConfidenceScore = 0,
    RelationshipSource Source = RelationshipSource.Heuristic,
    string RelationshipType = "Inferred"
);
