namespace DbKnowledgePortal.Api.Models;

public sealed record ExplanationRuleTraceEntry(
    string RuleId,
    string Category,
    bool Matched,
    int ScoreImpact,
    string Reason,
    string? Metric = null,
    string? Threshold = null
);
