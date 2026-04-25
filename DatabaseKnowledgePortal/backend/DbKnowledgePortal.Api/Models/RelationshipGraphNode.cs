namespace DbKnowledgePortal.Api.Models;

public sealed record RelationshipGraphNode(
    string Id,
    string Schema,
    string Table,
    bool IsFocus,
    string Role
);
