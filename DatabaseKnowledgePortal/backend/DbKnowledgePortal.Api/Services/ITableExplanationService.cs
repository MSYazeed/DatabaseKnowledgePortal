using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Services;

public interface ITableExplanationService
{
    TableExplanation Build(
        TableInfo table,
        IReadOnlyList<Annotation> annotations,
        IReadOnlyList<DatabaseObjectSummary> allTableSummaries);
}
