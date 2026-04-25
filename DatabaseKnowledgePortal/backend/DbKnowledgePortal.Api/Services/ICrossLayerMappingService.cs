using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Services;

public interface ICrossLayerMappingService
{
    CrossLayerDiscoveryResult GetDiscovery();
}
