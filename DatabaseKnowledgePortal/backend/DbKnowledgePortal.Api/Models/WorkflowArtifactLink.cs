namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowArtifactLink(
    string LinkId,
    string ArtifactType,
    string ArtifactId,
    string Role,
    string? ApiEndpointId,
    string? DbObjectId,
    string? XmlDocumentId,
    string? XmlBindingId,
    int ConfidenceScore,
    IReadOnlyList<string> Evidence
);
