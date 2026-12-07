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
$output = Join-Path $outputDirectory 'SettingsDiagnosticsQa.exe'

& $compiler /nologo /utf8output /target:exe /optimize+ /define:USAGEPEEK_QA `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Web.Extensions.dll `
    "/resource:$(Join-Path $root 'assets\usagepeek-logo.png'),UsagePeek.Assets.Logo.png" `
    "/out:$output" `
    (Join-Path $root 'UsageModels.cs') `
    (Join-Path $root 'DisplayModeSettings.cs') `
    (Join-Path $root 'DiagnosticsSnapshot.cs') `
    (Join-Path $root 'DpiAwareForm.cs') `
    (Join-Path $root 'AnimationFrameClock.cs') `
    (Join-Path $root 'UiTheme.cs') `
    (Join-Path $root 'UiControls.cs') `
    (Join-Path $root 'IconFactory.cs') `
    (Join-Path $root 'SelectionControls.cs') `
    (Join-Path $root 'SettingsForm.cs') `
    (Join-Path $PSScriptRoot 'SettingsDiagnosticsQa.cs')

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& $output
exit $LASTEXITCODE
