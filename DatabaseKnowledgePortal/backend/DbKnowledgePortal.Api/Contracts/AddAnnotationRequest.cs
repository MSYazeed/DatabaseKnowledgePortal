namespace DbKnowledgePortal.Api.Contracts;

public sealed record AddAnnotationRequest(
    string Author,
    string Text
);
