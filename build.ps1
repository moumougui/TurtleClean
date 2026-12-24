$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$outExe = Join-Path $dir "TurtleClean.exe"

$iconArgs = @()
if (Test-Path "$dir\app.ico") { $iconArgs += "/win32icon:$dir\app.ico"; $iconArgs += "/resource:$dir\app.ico,app.ico" }
if (Test-Path "$dir\app_logo.png") { $iconArgs += "/resource:$dir\app_logo.png,app_logo.png" }
if (Test-Path "$dir\turtle_sprite.png") { $iconArgs += "/resource:$dir\turtle_sprite.png,turtle_sprite.png" }

& $csc `
    /nologo `
    /target:winexe `
    /platform:x64 `
    /optimize+ `
    /utf8output `
    /win32manifest:"$dir\app.manifest" `
    @iconArgs `
    /out:"$outExe" `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    "$dir\AssemblyInfo.cs" `
    "$dir\Models.cs" `
    "$dir\SafePathHelper.cs" `
    "$dir\TurtleStats.cs" `
    "$dir\ModernControls.cs" `
    "$dir\TurtleMascot.cs" `
    "$dir\AppIconLoader.cs" `
    "$dir\AppDiscoveryEngine.cs" `
    "$dir\SuiteDetector.cs" `
    "$dir\DiskSizeCalculator.cs" `
    "$dir\DiskCleanerEngine.cs" `
    "$dir\PowerToolsEngine.cs" `
    "$dir\UninstallAndLeftoverEngine.cs" `
    "$dir\LeftoverDialog.cs" `
    "$dir\SuiteUninstallDialog.cs" `
    "$dir\DiskCleanerDialog.cs" `
    "$dir\ToolboxDialog.cs" `
    "$dir\MainForm.cs" `
    "$dir\Program.cs"

if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}
Write-Host "Build succeeded: $outExe ($((Get-Item $outExe).Length) bytes)"

$desktopDir = [Environment]::GetFolderPath("Desktop")
if (Test-Path $desktopDir) {
    $deskExe = Join-Path $desktopDir "TurtleClean.exe"
    try {
        Copy-Item -Path $outExe -Destination $deskExe -Force -ErrorAction Stop
        Write-Host "Synced to Desktop: $deskExe"
    } catch {
        Write-Warning "Desktop sync skipped (file in use): $deskExe"
    }
}
