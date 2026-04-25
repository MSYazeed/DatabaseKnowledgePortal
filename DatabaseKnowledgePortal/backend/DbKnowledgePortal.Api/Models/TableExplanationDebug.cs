namespace DbKnowledgePortal.Api.Models;

public sealed record TableExplanationDebug(
    IReadOnlyDictionary<string, double> AppliedThresholds,
    IReadOnlyDictionary<string, int> ClassificationScores,
    IReadOnlyList<ExplanationRuleTraceEntry> RuleTrace
);
