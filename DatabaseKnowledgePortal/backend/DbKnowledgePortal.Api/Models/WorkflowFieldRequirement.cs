namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowFieldRequirement(
    string RequirementId,
    string FieldName,
    string DataType,
    bool IsRequired,
    string Source,
    string AppliesToOperationKey,
    string? AppliesToApiEndpointId,
    int ConfidenceScore,
    IReadOnlyList<string> Evidence
);
