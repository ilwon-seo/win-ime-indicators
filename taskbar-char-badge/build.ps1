param(
    [switch]$SkipTests,
    [switch]$Install
)

$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$PluginDir = Join-Path $Root "com.local.currentchar.sdPlugin"
$ImagesDir = Join-Path $PluginDir "images"
$BuildDir = Join-Path $Root "build"
$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$WpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"

if (-not (Test-Path $Csc)) {
    throw "csc.exe not found at $Csc"
}

New-Item -ItemType Directory -Force -Path $ImagesDir | Out-Null
New-Item -ItemType Directory -Force -Path $BuildDir | Out-Null

# 1. Generate clean PNG icons required by Stream Deck manifest.json
Add-Type -AssemblyName System.Drawing
function New-CharIcon {
    param(
        [string]$Path,
        [int]$Size,
        [string]$Glyph,
        [string]$BgHex,
        [string]$AccentHex,
        [bool]$Underline
    )
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.Clear([System.Drawing.Color]::Transparent)

    $bg = [System.Drawing.ColorTranslator]::FromHtml($BgHex)
    $accent = [System.Drawing.ColorTranslator]::FromHtml($AccentHex)
    $pad = [int][Math]::Max(1, $Size * 0.04)
    $radius = [int][Math]::Max(2, $Size * 0.16)
    $rect = New-Object System.Drawing.Rectangle($pad, $pad, ($Size - $pad * 2), ($Size - $pad * 2))

    $pathObj = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $pathObj.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $pathObj.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $pathObj.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $pathObj.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $pathObj.CloseFigure()

    $brush = New-Object System.Drawing.SolidBrush($bg)
    $g.FillPath($brush, $pathObj)

    $penWidth = [float][Math]::Max(1, $Size * 0.035)
    $pen = New-Object System.Drawing.Pen($accent, $penWidth)
    $g.DrawPath($pen, $pathObj)

    $fontSize = [float]($Size * 0.52)
    $font = New-Object System.Drawing.Font("Malgun Gothic", $fontSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $fgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center

    $textRect = New-Object System.Drawing.RectangleF(0, (-$Size * 0.04), $Size, $Size)
    $g.DrawString($Glyph, $font, $fgBrush, $textRect, $sf)

    if ($Underline) {
        $barW = [float]($Size * 0.5)
        $barH = [float][Math]::Max(2, $Size * 0.06)
        $barX = ($Size - $barW) / 2.0
        $barY = $Size * 0.78
        $accentBrush = New-Object System.Drawing.SolidBrush($accent)
        $g.FillRectangle($accentBrush, $barX, $barY, $barW, $barH)
        $accentBrush.Dispose()
    }

    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $sf.Dispose(); $fgBrush.Dispose(); $font.Dispose(); $pen.Dispose(); $brush.Dispose()
    $pathObj.Dispose(); $g.Dispose(); $bmp.Dispose()
}

$hangulChar = [string][char]0xD55C # 한
New-CharIcon (Join-Path $ImagesDir "action.png") 20 $hangulChar "#15263D" "#58A6FF" $true
New-CharIcon (Join-Path $ImagesDir "action@2x.png") 40 $hangulChar "#15263D" "#58A6FF" $true
New-CharIcon (Join-Path $ImagesDir "category.png") 28 $hangulChar "#15263D" "#58A6FF" $true
New-CharIcon (Join-Path $ImagesDir "category@2x.png") 56 $hangulChar "#15263D" "#58A6FF" $true
New-CharIcon (Join-Path $ImagesDir "key.png") 72 $hangulChar "#12161C" "#2E62A1" $true
New-CharIcon (Join-Path $ImagesDir "key@2x.png") 144 $hangulChar "#12161C" "#2E62A1" $true
New-CharIcon (Join-Path $ImagesDir "plugin.png") 128 $hangulChar "#15263D" "#58A6FF" $true
New-CharIcon (Join-Path $ImagesDir "plugin@2x.png") 256 $hangulChar "#15263D" "#58A6FF" $true

# 2. Compile plugin executable (WinExe so no console window flashes in Stream Deck)
$SrcFiles = Get-ChildItem -Path (Join-Path $Root "src") -Filter "*.cs" | ForEach-Object { $_.FullName }
$OutExe = Join-Path $PluginDir "CurrentCharPlugin.exe"

Write-Host "Building $OutExe ..."
& $Csc /nologo /target:winexe /optimize+ /out:$OutExe `
    /reference:"$WpfDir\UIAutomationClient.dll" `
    /reference:"$WpfDir\UIAutomationTypes.dll" `
    /reference:"$WpfDir\WindowsBase.dll" `
    /reference:System.Web.Extensions.dll `
    /reference:System.Net.Http.dll `
    $SrcFiles

if ($LASTEXITCODE -ne 0) {
    throw "Plugin build failed with exit code $LASTEXITCODE"
}

# 3. Compile & run self-tests
if (-not $SkipTests) {
    $TestSrc = @(
        (Join-Path $Root "src\Models.cs"),
        (Join-Path $Root "src\HangulComposer.cs"),
        (Join-Path $Root "src\SvgKeyRenderer.cs"),
        (Join-Path $Root "src\UiaCharMonitor.cs"),
        (Join-Path $Root "src\KeyboardHookFallback.cs"),
        (Join-Path $Root "src\HybridCharTracker.cs"),
        (Join-Path $Root "tests\SelfTest.cs")
    )
    $TestExe = Join-Path $BuildDir "SelfTest.exe"
    Write-Host "Building & running SelfTest ..."
    & $Csc /nologo /target:exe /optimize+ /out:$TestExe `
        /reference:"$WpfDir\UIAutomationClient.dll" `
        /reference:"$WpfDir\UIAutomationTypes.dll" `
        /reference:"$WpfDir\WindowsBase.dll" `
        $TestSrc

    if ($LASTEXITCODE -ne 0) {
        throw "SelfTest build failed with exit code $LASTEXITCODE"
    }

    & $TestExe
    if ($LASTEXITCODE -ne 0) {
        throw "SelfTest failed with exit code $LASTEXITCODE"
    }
}

# 4. Optional install into Stream Deck Plugins folder
if ($Install) {
    $Target = Join-Path $env:APPDATA "Elgato\StreamDeck\Plugins\com.local.currentchar.sdPlugin"
    New-Item -ItemType Directory -Force -Path $Target | Out-Null
    Copy-Item -Path (Join-Path $PluginDir "*") -Destination $Target -Recurse -Force
    Write-Host "Installed plugin to $Target"
    Write-Host "Restart Elgato Stream Deck software to load the plugin."
}

Write-Host "Done."
