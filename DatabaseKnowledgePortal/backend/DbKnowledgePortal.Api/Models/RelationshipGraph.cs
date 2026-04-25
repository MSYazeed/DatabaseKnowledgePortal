namespace DbKnowledgePortal.Api.Models;

public sealed record RelationshipGraph(
    string FocusTableId,
    IReadOnlyList<RelationshipGraphNode> Nodes,
    IReadOnlyList<RelationshipGraphEdge> Edges,
    IReadOnlyList<InferredRelationship> InferredRelationships
);
