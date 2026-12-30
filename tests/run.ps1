param([switch]$GeminiClientLive)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}

if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'Windows .NET Framework compiler was not found.'
}

$outputDirectory = Join-Path $root 'bin'
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$output = Join-Path $outputDirectory 'ParserQa.exe'

& $compiler /nologo /utf8output /target:exe /optimize+ `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Web.Extensions.dll `
    "/out:$output" `
    (Join-Path $root 'UsageModels.cs') `
    (Join-Path $root 'CodexResponseParser.cs') `
    (Join-Path $PSScriptRoot 'ParserQa.cs')

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& $output
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$output = Join-Path $outputDirectory 'AdditionalUsageQa.exe'
$usagePeekUiaDirectory = Join-Path (Split-Path -Parent $compiler) 'WPF'
& $compiler /nologo /utf8output /target:exe /optimize+ `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Web.Extensions.dll `
    "/reference:$(Join-Path $usagePeekUiaDirectory 'UIAutomationClient.dll')" `
    "/reference:$(Join-Path $usagePeekUiaDirectory 'UIAutomationTypes.dll')" `
    "/out:$output" `
    (Join-Path $root 'AdditionalUsageReader.cs') `
    (Join-Path $root 'AnnualUsage.cs') `
    (Join-Path $root 'AntigravityUsageDatabase.cs') `
    (Join-Path $root 'AntigravityTpsMonitor.cs') `
    (Join-Path $root 'ClaudeCodeTpsMonitor.cs') `
    (Join-Path $root 'CodexTpsMonitor.cs') `
    (Join-Path $root 'CodexResponseParser.cs') `
    (Join-Path $root 'SourceQuotaStatusLine.cs') `
    (Join-Path $root 'AntigravityDesktopStatus.cs') `
    (Join-Path $root 'AntigravityCliQuota.cs') `
    (Join-Path $root 'GeminiWebQuota.cs') `
    (Join-Path $root 'GeminiWebUsagePage.cs') `
    (Join-Path $root 'QuotaOverview.cs') `
    (Join-Path $root 'UsageModels.cs') `
    (Join-Path $root 'UsageCache.cs') `
    (Join-Path $root 'LocalUsageScanner.cs') `
    (Join-Path $root 'OpenAiModelPrices.cs') `
    (Join-Path $root 'AntigravityModelPrices.cs') `
    (Join-Path $root 'QuotaHistory.cs') `
    (Join-Path $PSScriptRoot 'AdditionalUsageQa.cs')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if ($GeminiClientLive) {
    & $output --gemini-client-live
    exit $LASTEXITCODE
}
& $output
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& (Join-Path $PSScriptRoot 'run-local-usage.ps1')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& (Join-Path $PSScriptRoot 'run-reset-credit-notification.ps1')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& (Join-Path $PSScriptRoot 'run-pet-mode.ps1')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& (Join-Path $PSScriptRoot 'run-animation-clock.ps1')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& (Join-Path $PSScriptRoot 'run-continuous-rig.ps1')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& (Join-Path $PSScriptRoot 'run-taskbar-recovery.ps1')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& (Join-Path $PSScriptRoot 'run-update-rollback.ps1')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& (Join-Path $PSScriptRoot 'run-settings-diagnostics.ps1')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& (Join-Path $PSScriptRoot 'run-dpi-layout.ps1')
exit $LASTEXITCODE
