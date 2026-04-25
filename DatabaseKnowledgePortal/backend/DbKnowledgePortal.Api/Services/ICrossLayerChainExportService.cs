using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Services;

public interface ICrossLayerChainExportService
{
    CrossLayerChainExportResult GetFullChains(string minimumConfidence, string groupBy);
}
