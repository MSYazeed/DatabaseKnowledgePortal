namespace DbKnowledgePortal.Api.Models;

public sealed record RelationshipGraphEdge(
    string FromId,
    string ToId,
    string Label,
    ConfidenceLevel Confidence,
    bool Inferred,
    int ConfidenceScore = 0,
    RelationshipSource Source = RelationshipSource.ForeignKey,
    string Reason = ""
);
