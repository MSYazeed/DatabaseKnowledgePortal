namespace DbKnowledgePortal.Api.Models;

public sealed record DatabaseObjectSummary(
    string Id,
    string Schema,
    string Name,
    DatabaseObjectType ObjectType,
    string Summary,
    string Domain,
    int ConnectionScore
);
