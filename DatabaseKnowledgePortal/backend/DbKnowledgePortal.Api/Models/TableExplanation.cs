namespace DbKnowledgePortal.Api.Models;

public sealed record TableExplanation(
    string Representation,
    TableClassification Classification,
    IReadOnlyList<string> ClassificationReasons,
    ConnectivityRole ConnectivityRole,
    IReadOnlyList<string> ConnectivityReasons,
    TableConnectionSummary ConnectionSummary,
    IReadOnlyList<ExplanationWarning> Warnings,
    IReadOnlyList<string> Badges,
    TableExplanationDebug? Debug = null
);
