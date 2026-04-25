namespace DbKnowledgePortal.Api.Models;

public sealed record XmlDocumentInfo(
    string DocumentId,
    string FilePath,
    string RootElement,
    IReadOnlyList<string> Identifiers,
    IReadOnlyList<string> ReferencedServices,
    IReadOnlyList<string> ReferencedEntities,
    IReadOnlyList<string> ReferencedDbObjects
);
