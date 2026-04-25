param(
    [string]$BaseUrl = "http://localhost:5016/api/workflows",
    [string[]]$WorkflowIds = @(),
    [string]$CompareLeft = "",
    [string]$CompareRight = "",
    [int]$MaxItems = 6,
    [string]$OutputPath = ""
)

$ErrorActionPreference = "Stop"

function Build-SummaryUrl {
    param(
        [string]$Root,
        [string[]]$Ids,
        [int]$Items
    )

    $parts = @("maxItems=$Items")
    foreach ($id in $Ids) {
        if ([string]::IsNullOrWhiteSpace($id)) {
            continue
        }

        $parts += "workflowIds=$([System.Uri]::EscapeDataString($id.Trim()))"
    }

    return "$Root/review-summary?" + ($parts -join "&")
}

function Clamp-Value {
    param(
        [int]$Value,
        [int]$Min,
        [int]$Max
    )

    if ($Value -lt $Min) {
        return $Min
    }

    if ($Value -gt $Max) {
        return $Max
    }

    return $Value
}

function Write-WorkflowSummary {
    param([pscustomobject]$Summary)

    Write-Host "review generated: $($Summary.generatedAtUtc)"
    Write-Host "requested=$($Summary.requestedCount) found=$($Summary.foundCount) missing=$($Summary.missingWorkflowIds.Count)"

    if ($Summary.missingWorkflowIds.Count -gt 0) {
        Write-Host "missing workflow ids: $($Summary.missingWorkflowIds -join ', ')"
    }

    foreach ($wf in $Summary.workflows) {
        $artifactShape = ($wf.artifactTypeSummary | ForEach-Object { "$($_.artifactType)=$($_.count)" }) -join ", "
        $steps = ($wf.topSteps | Select-Object -First 4) -join " | "
        $pre = ($wf.topPreconditions | Select-Object -First 4) -join ", "
        $fields = ($wf.requiredFields | Select-Object -First 6) -join ", "

        Write-Host ""
        Write-Host "[$($wf.workflowId)] $($wf.name)"
        Write-Host "  conf=$($wf.confidenceScore) steps=$($wf.stepCount) pre=$($wf.preconditionCount) reqFields=$($wf.requiredFieldCount) optFields=$($wf.optionalFieldCount) artifacts=$($wf.artifactCount)"
        Write-Host "  steps: $steps"
        Write-Host "  prerequisites: $pre"
        Write-Host "  required fields: $fields"
        Write-Host "  artifact types: $artifactShape"
    }
}

function Write-WorkflowCompare {
    param([pscustomobject]$Compare)

    Write-Host ""
    Write-Host "compare: $($Compare.left.workflowId) vs $($Compare.right.workflowId)"
    Write-Host "sharedSteps=$($Compare.sharedStepRoutes.Count) leftOnly=$($Compare.leftOnlyStepRoutes.Count) rightOnly=$($Compare.rightOnlyStepRoutes.Count)"
    Write-Host "sharedPreconditions=$($Compare.sharedPreconditions.Count) leftOnlyPre=$($Compare.leftOnlyPreconditions.Count) rightOnlyPre=$($Compare.rightOnlyPreconditions.Count)"

    if ($Compare.leftOnlyStepRoutes.Count -gt 0) {
        Write-Host "left only steps: $($Compare.leftOnlyStepRoutes -join ' | ')"
    }

    if ($Compare.rightOnlyStepRoutes.Count -gt 0) {
        Write-Host "right only steps: $($Compare.rightOnlyStepRoutes -join ' | ')"
    }
}

$summaryUrl = Build-SummaryUrl -Root $BaseUrl -Ids $WorkflowIds -Items (Clamp-Value -Value $MaxItems -Min 1 -Max 20)
$summary = Invoke-RestMethod $summaryUrl
Write-WorkflowSummary -Summary $summary

$compare = $null
if (-not [string]::IsNullOrWhiteSpace($CompareLeft) -and -not [string]::IsNullOrWhiteSpace($CompareRight)) {
    $left = [System.Uri]::EscapeDataString($CompareLeft.Trim())
    $right = [System.Uri]::EscapeDataString($CompareRight.Trim())
    $compareUrl = "$BaseUrl/compare?leftWorkflowId=$left&rightWorkflowId=$right&maxItems=$(Clamp-Value -Value $MaxItems -Min 1 -Max 30)"
    $compare = Invoke-RestMethod $compareUrl
    Write-WorkflowCompare -Compare $compare
}

if (-not [string]::IsNullOrWhiteSpace($OutputPath)) {
    $payload = [pscustomobject]@{
        generatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
        summary = $summary
        compare = $compare
    }

    $json = $payload | ConvertTo-Json -Depth 12
    Set-Content -Path $OutputPath -Value $json -Encoding UTF8
    Write-Host ""
    Write-Host "wrote review export: $OutputPath"
}
