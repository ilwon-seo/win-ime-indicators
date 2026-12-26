param(
    [switch]$SkipTest,
    [switch]$Run
)

$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$BuildDir = Join-Path $Root "build"
$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$WpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"

if (-not (Test-Path $Csc)) {
    throw "csc.exe not found at $Csc"
}

New-Item -ItemType Directory -Force -Path $BuildDir | Out-Null

$SharedSrc = @(
    (Join-Path $Root "src\Models.cs"),
    (Join-Path $Root "src\HangulComposer.cs"),
    (Join-Path $Root "src\UiaCharMonitor.cs"),
    (Join-Path $Root "src\KeyboardHookFallback.cs"),
    (Join-Path $Root "src\HybridCharTracker.cs")
)
$TaskbarSrc = Get-ChildItem -Path (Join-Path $Root "src-taskbar") -Filter "*.cs" | ForEach-Object { $_.FullName }
$OutExe = Join-Path $BuildDir "TaskbarCharBadge.exe"

Write-Host "Building $OutExe ..."
& $Csc /nologo /target:winexe /optimize+ /out:$OutExe `
    /reference:"$WpfDir\UIAutomationClient.dll" `
    /reference:"$WpfDir\UIAutomationTypes.dll" `
    /reference:"$WpfDir\WindowsBase.dll" `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    $SharedSrc $TaskbarSrc

if ($LASTEXITCODE -ne 0) {
    throw "TaskbarCharBadge build failed with exit code $LASTEXITCODE"
}

if (-not $SkipTest) {
    Write-Host "Running smoke test ..."
    $proc = Start-Process -FilePath $OutExe -ArgumentList "--smoke-test" -Wait -PassThru
    if ($proc.ExitCode -ne 0) {
        throw "Smoke test failed with exit code $($proc.ExitCode)"
    }
    Write-Host "Smoke test passed (exit code 0)."
}

if ($Run) {
    Start-Process -FilePath $OutExe
    Write-Host "Started $OutExe"
}

Write-Host "Done."
