namespace DbKnowledgePortal.Api.Models;

public sealed record DependencyInfo(
    string ObjectSchema,
    string ObjectName,
    DatabaseObjectType ObjectType,
    string DependencyType,
    string Notes
);
