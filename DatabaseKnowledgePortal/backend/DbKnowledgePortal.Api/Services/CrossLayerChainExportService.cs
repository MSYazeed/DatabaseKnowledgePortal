using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Services;

public sealed class CrossLayerChainExportService : ICrossLayerChainExportService
{
    private static readonly IReadOnlyList<string> ConfidenceRules =
    [
        "R1 DbToApi: explicit DB object reference in API source file => High (95)",
        "R1a DbToApi: inferred DB object with strong route+handler token alignment => High (89)",
        "R1b DbToApi: inferred DB object from route/handler/type token overlap => Medium (74)",
        "R2 ApiToXml: XML service reference contains API route fragment => High (90)",
        "R3 ApiToXml: token overlap between API metadata and XML binding => Medium (70)",
        "R4 DbToApiToXml: deterministic chain evidence from explicit DB reference => High (92)",
        "R4a DbToApiToXml: deterministic chain evidence from strong route+handler DB inference => High (86)",
        "R4b DbToApiToXml: deterministic chain evidence from inferred DB token => Medium (72)",
        "R5 Full chain overall confidence = minimum confidence of required links (DbToApi, ApiToXml, DbToApiToXml)"
    ];

    private readonly ICrossLayerMappingService _mappingService;

    public CrossLayerChainExportService(ICrossLayerMappingService mappingService)
    {
        _mappingService = mappingService;
    }

    public CrossLayerChainExportResult GetFullChains(string minimumConfidence, string groupBy)
    {
        var discovery = _mappingService.GetDiscovery();
        var minLevel = ParseConfidence(minimumConfidence);
        var normalizedGroupBy = NormalizeGroupBy(groupBy);

        var apiById = discovery.ApiEndpoints.ToDictionary(item => item.EndpointId, item => item, StringComparer.OrdinalIgnoreCase);
        var xmlDocById = discovery.XmlDocuments.ToDictionary(item => item.DocumentId, item => item, StringComparer.OrdinalIgnoreCase);
        var xmlBindingById = discovery.XmlBindings.ToDictionary(item => item.BindingId, item => item, StringComparer.OrdinalIgnoreCase);

        var dbToApiLinks = discovery.DataFlowLinks
            .Where(link => link.LinkType.Equals("DbToApi", StringComparison.OrdinalIgnoreCase))
            .ToLookup(link => BuildDbApiKey(link.DbObjectId, link.ApiEndpointId), StringComparer.OrdinalIgnoreCase);

        var apiToXmlLinks = discovery.DataFlowLinks
            .Where(link => link.LinkType.Equals("ApiToXml", StringComparison.OrdinalIgnoreCase))
            .ToLookup(link => BuildApiXmlKey(link.ApiEndpointId, link.XmlDocumentId, link.XmlBindingId), StringComparer.OrdinalIgnoreCase);

        var seeds = discovery.DataFlowLinks
            .Where(link => link.LinkType.Equals("DbToApiToXml", StringComparison.OrdinalIgnoreCase) &&
                           !string.IsNullOrWhiteSpace(link.DbObjectId) &&
                           !string.IsNullOrWhiteSpace(link.ApiEndpointId) &&
                           (!string.IsNullOrWhiteSpace(link.XmlBindingId) || !string.IsNullOrWhiteSpace(link.XmlDocumentId)))
            .OrderBy(link => link.DbObjectId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(link => link.ApiEndpointId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(link => link.XmlBindingId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(link => link.XmlDocumentId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var chains = new List<CrossLayerFullChain>();
        var warnings = new List<string>(discovery.Warnings);

        foreach (var seed in seeds)
        {
            var dbApiCandidates = dbToApiLinks[BuildDbApiKey(seed.DbObjectId, seed.ApiEndpointId)].ToList();
            if (dbApiCandidates.Count == 0)
            {
                continue;
            }

            var apiXmlCandidates = apiToXmlLinks[BuildApiXmlKey(seed.ApiEndpointId, seed.XmlDocumentId, seed.XmlBindingId)].ToList();
            if (apiXmlCandidates.Count == 0)
            {
                apiXmlCandidates = discovery.DataFlowLinks
                    .Where(link => link.LinkType.Equals("ApiToXml", StringComparison.OrdinalIgnoreCase) &&
                                   string.Equals(link.ApiEndpointId, seed.ApiEndpointId, StringComparison.OrdinalIgnoreCase) &&
                                   (string.Equals(link.XmlBindingId, seed.XmlBindingId, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(link.XmlDocumentId, seed.XmlDocumentId, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
            }

            if (apiXmlCandidates.Count == 0)
            {
                continue;
            }

            var dbToApi = SelectHighestLink(dbApiCandidates);
            var apiToXml = SelectHighestLink(apiXmlCandidates);

            var assessedSeed = AssessLink(seed);
            var assessedDbToApi = AssessLink(dbToApi);
            var assessedApiToXml = AssessLink(apiToXml);

            var requiredConfidence = new[]
            {
                assessedDbToApi.Confidence,
                assessedApiToXml.Confidence,
                assessedSeed.Confidence
            };

            var overallConfidence = MinConfidence(requiredConfidence);
            if (!MeetsMinimum(overallConfidence, minLevel))
            {
                continue;
            }

            var overallScore = new[]
            {
                assessedDbToApi.ConfidenceScore,
                assessedApiToXml.ConfidenceScore,
                assessedSeed.ConfidenceScore
            }.Min();

            var api = apiById.GetValueOrDefault(seed.ApiEndpointId ?? string.Empty);
            var xmlDocumentId = ResolveXmlDocumentId(seed, apiToXml);
            var xmlDoc = xmlDocById.GetValueOrDefault(xmlDocumentId ?? string.Empty);
            var xmlBindingId = ResolveXmlBindingId(seed, apiToXml);
            var xmlBinding = xmlBindingById.GetValueOrDefault(xmlBindingId ?? string.Empty);

            var chainId = BuildChainId(seed.DbObjectId!, seed.ApiEndpointId!, xmlDocumentId, xmlBindingId);

            chains.Add(new CrossLayerFullChain(
                chainId,
                seed.DbObjectId!,
                seed.ApiEndpointId!,
                api?.RouteTemplate ?? string.Empty,
                api?.HandlerName ?? string.Empty,
                api?.SourceFilePath ?? string.Empty,
                api?.ServiceTypes ?? Array.Empty<string>(),
                xmlDocumentId ?? string.Empty,
                xmlDoc?.FilePath ?? string.Empty,
                xmlBindingId,
                xmlBinding?.XmlPath,
                xmlBinding?.Kind,
                overallConfidence,
                overallScore,
                new[] { assessedDbToApi, assessedApiToXml, assessedSeed }));
        }

        var distinctChains = chains
            .GroupBy(item => item.ChainId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(item => item.DbObjectId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ApiRoute, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.XmlDocumentPath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var groups = BuildGroups(distinctChains, normalizedGroupBy);

        return new CrossLayerChainExportResult(
            discovery.GeneratedAtUtc,
            minLevel.ToString(),
            normalizedGroupBy,
            distinctChains.Count,
            ConfidenceRules,
            distinctChains,
            groups,
            warnings);
    }

    private static DataFlowLink SelectHighestLink(IReadOnlyList<DataFlowLink> candidates)
    {
        return candidates
            .OrderByDescending(item => AssessLink(item).ConfidenceScore)
            .ThenBy(item => item.LinkId, StringComparer.OrdinalIgnoreCase)
            .First();
    }

    private static string BuildDbApiKey(string? dbObjectId, string? apiEndpointId)
    {
        return $"{dbObjectId ?? string.Empty}|{apiEndpointId ?? string.Empty}";
    }

    private static string BuildApiXmlKey(string? apiEndpointId, string? xmlDocumentId, string? xmlBindingId)
    {
        return $"{apiEndpointId ?? string.Empty}|{xmlDocumentId ?? string.Empty}|{xmlBindingId ?? string.Empty}";
    }

    private static string BuildChainId(string dbObjectId, string apiEndpointId, string? xmlDocumentId, string? xmlBindingId)
    {
        return $"chain:{dbObjectId}:{apiEndpointId}:{xmlDocumentId ?? string.Empty}:{xmlBindingId ?? string.Empty}".ToLowerInvariant();
    }

    private static string? ResolveXmlDocumentId(DataFlowLink seed, DataFlowLink apiToXml)
    {
        if (!string.IsNullOrWhiteSpace(seed.XmlDocumentId))
        {
            return seed.XmlDocumentId;
        }

        return apiToXml.XmlDocumentId;
    }

    private static string? ResolveXmlBindingId(DataFlowLink seed, DataFlowLink apiToXml)
    {
        if (!string.IsNullOrWhiteSpace(seed.XmlBindingId))
        {
            return seed.XmlBindingId;
        }

        return apiToXml.XmlBindingId;
    }

    private static IReadOnlyList<CrossLayerChainGroup> BuildGroups(
        IReadOnlyList<CrossLayerFullChain> chains,
        string groupBy)
    {
        if (groupBy.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return Array.Empty<CrossLayerChainGroup>();
        }

        if (groupBy.Equals("db", StringComparison.OrdinalIgnoreCase))
        {
            return chains
                .GroupBy(item => item.DbObjectId, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => new CrossLayerChainGroup("db", group.Key, group.Count(), group.ToList()))
                .ToList();
        }

        return chains
            .GroupBy(item => item.ApiEndpointId, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new CrossLayerChainGroup("api", group.Key, group.Count(), group.ToList()))
            .ToList();
    }

    private static ChainConfidenceLevel ParseConfidence(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return ChainConfidenceLevel.High;
        }

        return Enum.TryParse<ChainConfidenceLevel>(value, true, out var parsed)
            ? parsed
            : ChainConfidenceLevel.High;
    }

    private static string NormalizeGroupBy(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "none";
        }

        if (value.Equals("db", StringComparison.OrdinalIgnoreCase))
        {
            return "db";
        }

        if (value.Equals("api", StringComparison.OrdinalIgnoreCase))
        {
            return "api";
        }

        return "none";
    }

    private static ChainConfidenceLevel MinConfidence(IEnumerable<ChainConfidenceLevel> levels)
    {
        var min = ChainConfidenceLevel.High;
        foreach (var level in levels)
        {
            if (Rank(level) < Rank(min))
            {
                min = level;
            }
        }

        return min;
    }

    private static bool MeetsMinimum(ChainConfidenceLevel level, ChainConfidenceLevel minimum)
    {
        return Rank(level) >= Rank(minimum);
    }

    private static int Rank(ChainConfidenceLevel level)
    {
        return level switch
        {
            ChainConfidenceLevel.Low => 1,
            ChainConfidenceLevel.Medium => 2,
            ChainConfidenceLevel.High => 3,
            _ => 1
        };
    }

    private static CrossLayerChainLinkDetail AssessLink(DataFlowLink link)
    {
        var (source, confidence, score, reason) = link.LinkType switch
        {
            "DbToApi" when link.Evidence.Contains("strong route+handler", StringComparison.OrdinalIgnoreCase) =>
                ("ApiTokenInferenceStrong", ChainConfidenceLevel.High, 89, "DB object strongly inferred from aligned API route and handler tokens."),

            "DbToApi" when link.Evidence.Contains("inferred", StringComparison.OrdinalIgnoreCase) =>
                ("ApiTokenInference", ChainConfidenceLevel.Medium, 74, "DB object inferred from API route/handler/type token overlap."),

            "DbToApi" =>
                ("ApiSourceScan", ChainConfidenceLevel.High, 95, "Explicit DB object reference in API source file."),

            "ApiToXml" when link.Evidence.Contains("route fragment", StringComparison.OrdinalIgnoreCase) =>
                ("XmlServiceRouteReference", ChainConfidenceLevel.High, 90, "XML service reference directly contains API route fragment."),

            "ApiToXml" when link.Evidence.Contains("token overlap", StringComparison.OrdinalIgnoreCase) =>
                ("ApiXmlTokenOverlap", ChainConfidenceLevel.Medium, 70, "API and XML token overlap detected."),

            "DbToApiToXml" when link.Evidence.Contains("strong route+handler", StringComparison.OrdinalIgnoreCase) =>
                ("DeterministicChainComposerStrong", ChainConfidenceLevel.High, 86, "Chain emitted from strong DB token inference with deterministic XML/API match."),

            "DbToApiToXml" when link.Evidence.Contains("inferred", StringComparison.OrdinalIgnoreCase) =>
                ("DeterministicChainComposer", ChainConfidenceLevel.Medium, 72, "Chain emitted from inferred DB token and XML/API deterministic match."),

            "DbToApiToXml" when link.Evidence.Contains("Deterministic chain", StringComparison.OrdinalIgnoreCase) =>
                ("DeterministicChainComposer", ChainConfidenceLevel.High, 92, "Chain emitted by deterministic DB->API->XML rule."),

            "DbToXml" =>
                ("XmlDbReference", ChainConfidenceLevel.High, 88, "DB object reference appears directly in XML metadata."),

            _ =>
                ("GenericDeterministicRule", ChainConfidenceLevel.Low, 50, "No explicit high-confidence rule matched; retained as low-confidence deterministic evidence.")
        };

        return new CrossLayerChainLinkDetail(
            link.LinkId,
            link.LinkType,
            source,
            confidence,
            score,
            reason,
            link.Evidence);
    }
}
