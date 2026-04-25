namespace DbKnowledgePortal.Api.Models;

public sealed record ExplanationWarning(
    string Code,
    string Severity,
    string Message,
    string Reason
);
