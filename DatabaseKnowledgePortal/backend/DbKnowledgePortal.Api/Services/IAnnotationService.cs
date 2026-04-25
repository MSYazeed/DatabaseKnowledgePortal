using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Services;

public interface IAnnotationService
{
    IReadOnlyList<Annotation> GetAnnotations(string schema, string tableName);

    Annotation AddAnnotation(string schema, string tableName, AnnotationInput input);

    Annotation? UpdateAnnotation(string schema, string tableName, Guid annotationId, AnnotationInput input);

    bool DeleteAnnotation(string schema, string tableName, Guid annotationId);

    IReadOnlyList<Annotation> GetAnnotations(string objectId);

    Annotation AddAnnotation(string objectId, string author, string text);
}
