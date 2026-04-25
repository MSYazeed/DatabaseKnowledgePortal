namespace DbKnowledgePortal.Api.Models;

public sealed record XmlBindingInfo(
    string BindingId,
    string DocumentId,
    string FilePath,
    string XmlPath,
    string Kind,
    string Key,
    string Value,
    IReadOnlyList<string> ReferencedServices,
    IReadOnlyList<string> ReferencedEntities,
    IReadOnlyList<string> ReferencedDbObjects
);
