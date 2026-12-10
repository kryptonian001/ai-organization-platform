$ErrorActionPreference = "Stop"

# Resolve paths relative to the script directory.
$repositoryRoot = Split-Path -Parent $PSScriptRoot

$path = Join-Path $repositoryRoot `
    "src/Agents.WebAPI/appsettings.json"

if (-not (Test-Path -LiteralPath $path)) {
    throw "Configuration file not found: $path"
}

$config = Get-Content -LiteralPath $path -Raw |
    ConvertFrom-Json

if ($null -eq $config) {
    throw "Configuration deserialization failed."
}

function Set-JsonProperty {
    param(
        [Parameter(Mandatory = $true)]
        [PSCustomObject]$Object,

        [Parameter(Mandatory = $true)]
        [string]$Name,

        [AllowNull()]
        $Value
    )

    if ($null -ne $Object.PSObject.Properties[$Name]) {
        $Object.$Name = $Value
    }
    else {
        $Object | Add-Member `
            -MemberType NoteProperty `
            -Name $Name `
            -Value $Value
    }
}

$approvedAt = [DateTimeOffset]::UtcNow

# Conservative verification-date marker,
# not an observed verification timestamp.
$verifiedAt = [DateTimeOffset]::Parse(
    "2026-12-06T08:00:00Z"
)

if ($approvedAt -lt $verifiedAt) {
    throw "Approval cannot precede verification."
}

$effectiveAt = [DateTimeOffset]::Parse(
    "2026-12-07T00:00:00Z"
)

if ($effectiveAt -lt $approvedAt) {
    $effectiveAt = $approvedAt
}

if ($null -eq $config.OpenAI) {

    Set-JsonProperty `
        -Object $config `
        -Name "OpenAI" `
        -Value ([PSCustomObject]@{})

    Write-Host "Created OpenAI configuration section."
}

if ($null -eq $config.Financial.Pricing.Entries) {
    throw "Financial pricing entries are missing."
}

$entries = @($config.Financial.Pricing.Entries)

if ($entries.Count -ne 2) {
    throw "Unexpected pricing entry count."
}

$expectedRates = @{
    Standard = @{
        Id = "65ed2e8c-2a81-48d3-82b8-1598e3d811e1"
        Input = [decimal]0.10
        Cached = [decimal]0.01
        Output = [decimal]0.50
    }

    Fast = @{
        Id = "4af914ba-e551-489a-87e8-ccfb40bcba32"
        Input = [decimal]0.20
        Cached = [decimal]0.02
        Output = [decimal]1.00
    }
}

# Validate both pricing definitions before modifying them.
foreach ($tier in @("Standard", "Fast")) {

    $matches = @(
        $entries | Where-Object {
            $_.Provider -eq "OpenAI" -and
            $_.Model -ceq "gpt-6-luna" -and
            $_.ProcessingTier -ceq $tier
        }
    )

    if ($matches.Count -ne 1) {
        throw "Missing or duplicate pricing tier: $tier"
    }

    $entry = $matches[0]
    $expected = $expectedRates[$tier]

    if (
        $entry.PricingId -ne $expected.Id -or
        [decimal]$entry.InputPricePerMillionTokens `
            -ne $expected.Input -or
        [decimal]$entry.CachedInputPricePerMillionTokens `
            -ne $expected.Cached -or
        [decimal]$entry.OutputPricePerMillionTokens `
            -ne $expected.Output
    ) {
        throw "Pricing differs from approved rates: $tier"
    }

    if (
        $entry.Currency -cne "USD" -or
        $entry.BillingProfile -cne "StandardTextTokens"
    ) {
        throw "Unexpected billing configuration: $tier"
    }
}

# Update runtime configuration.
Set-JsonProperty $config.OpenAI `
    "Model" "gpt-6-luna"

Set-JsonProperty $config.OpenAI `
    "ProcessingTier" "Standard"

# Update approved pricing metadata.
foreach ($entry in $entries) {

    Set-JsonProperty $entry `
        "VerifiedAt" $verifiedAt.ToString("O")

    Set-JsonProperty $entry `
        "ApprovedBy" "OWNER-0001"

    Set-JsonProperty $entry `
        "ApprovedAt" $approvedAt.ToString("O")

    Set-JsonProperty $entry `
        "ApprovalReference" "FIN-CATALOG-003-APPROVAL-001"

    Set-JsonProperty $entry `
        "EffectiveFrom" $effectiveAt.ToString("O")

    Set-JsonProperty $entry `
        "MaximumSupportedInputTokens" 272000

    Set-JsonProperty $entry `
        "RequiresAdditionalBillingReconciliation" $true

    $entry.PSObject.Properties.Remove(
        "ProviderEffectiveFrom"
    )
}

# Serialize and validate before writing.
$json = $config | ConvertTo-Json -Depth 30

$null = $json | ConvertFrom-Json

# Write UTF-8 without a byte-order mark.
$encoding = New-Object System.Text.UTF8Encoding($false)

[System.IO.File]::WriteAllText(
    $path,
    $json,
    $encoding
)

Write-Host ""
Write-Host "Configuration migration completed." `
    -ForegroundColor Green

Write-Host "Configuration:          $path"
Write-Host "Verification marker:    $verifiedAt"
Write-Host "Approval recorded:      $approvedAt"
Write-Host "Organization effective: $effectiveAt"
Write-Host "Approval reference:     FIN-CATALOG-003-APPROVAL-001"