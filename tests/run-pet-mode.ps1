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
$output = Join-Path $outputDirectory 'PetModeQa.exe'

& $compiler /nologo /utf8output /target:exe /optimize+ /define:USAGEPEEK_QA `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Web.Extensions.dll `
    "/resource:$(Join-Path $root 'assets\pet-whale-maid-curled.png'),UsagePeek.Assets.PetWhaleMaidCurled.png" `
    "/resource:$(Join-Path $root 'assets\pet-phoebe-chibi.png'),UsagePeek.Assets.PetPhoebeChibi.png" `
    "/resource:$(Join-Path $root 'assets\pet-chatgpt-girl.png'),UsagePeek.Assets.PetChatGptGirl.png" `
    "/resource:$(Join-Path $root 'assets\pet-claude-girl.png'),UsagePeek.Assets.PetClaudeGirl.png" `
    "/resource:$(Join-Path $root 'assets\pet-milk-frog.png'),UsagePeek.Assets.PetMilkFrog.png" `
    "/resource:$(Join-Path $root 'assets\clawd\clawd-idle-living.gif'),UsagePeek.Assets.Clawd.clawd-idle-living.gif" `
    "/resource:$(Join-Path $root 'assets\clawd\clawd-crab-walking.gif'),UsagePeek.Assets.Clawd.clawd-crab-walking.gif" `
    "/resource:$(Join-Path $root 'assets\clawd\clawd-happy.gif'),UsagePeek.Assets.Clawd.clawd-happy.gif" `
    "/resource:$(Join-Path $root 'assets\clawd\clawd-working-confused.gif'),UsagePeek.Assets.Clawd.clawd-working-confused.gif" `
    "/resource:$(Join-Path $root 'assets\clawd\clawd-working-typing.gif'),UsagePeek.Assets.Clawd.clawd-working-typing.gif" `
    "/resource:$(Join-Path $root 'assets\clawd\LICENSE.txt'),UsagePeek.Assets.Clawd.LICENSE.txt" `
    "/resource:$(Join-Path $root 'assets\petpet-hand-v2.png'),UsagePeek.Assets.PetpetHandV2.png" `
    "/out:$output" `
    (Join-Path $root 'DpiAwareForm.cs') `
    (Join-Path $root 'UiTheme.cs') `
    (Join-Path $root 'DisplayModeSettings.cs') `
    (Join-Path $root 'UsageModels.cs') `
    (Join-Path $root 'PetHolidays.cs') `
    (Join-Path $root 'PetForm.cs') `
    (Join-Path $root 'PetRigAnimation.cs') `
    (Join-Path $root 'PetGifAnimation.cs') `
    (Join-Path $root 'AnimationFrameClock.cs') `
    (Join-Path $root 'LayeredPetSurface.cs') `
    (Join-Path $PSScriptRoot 'PetModeQa.cs')

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

& $output
exit $LASTEXITCODE
