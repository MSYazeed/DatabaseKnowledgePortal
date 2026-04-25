namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowStep(
    string StepId,
    int Sequence,
    string OperationKey,
    string Action,
    string Title,
    string Description,
    string ApiEndpointId,
    string HttpMethod,
    string RouteTemplate,
    string HandlerName,
    int ConfidenceScore,
    IReadOnlyList<string> Evidence
);
