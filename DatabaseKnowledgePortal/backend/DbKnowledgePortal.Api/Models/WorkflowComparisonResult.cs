namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowComparisonResult(
    DateTimeOffset GeneratedAtUtc,
    WorkflowReviewSummaryEntry Left,
    WorkflowReviewSummaryEntry Right,
    IReadOnlyList<string> SharedStepRoutes,
    IReadOnlyList<string> LeftOnlyStepRoutes,
    IReadOnlyList<string> RightOnlyStepRoutes,
    IReadOnlyList<string> SharedPreconditions,
    IReadOnlyList<string> LeftOnlyPreconditions,
    IReadOnlyList<string> RightOnlyPreconditions,
    IReadOnlyList<string> SharedRequiredFields,
    IReadOnlyList<string> LeftOnlyRequiredFields,
    IReadOnlyList<string> RightOnlyRequiredFields,
    IReadOnlyList<string> Notes
);
