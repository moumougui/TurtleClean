$ErrorActionPreference = "Stop"
$instDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Split-Path -Parent $instDir
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

# Ensure main app is freshly built first
powershell -NoProfile -ExecutionPolicy Bypass -File "$rootDir\build.ps1"
if ($LASTEXITCODE -ne 0) { throw "Main app build failed" }

$outSetup = Join-Path $rootDir "TurtleClean_Setup_v1.2.exe"

& $csc `
    /nologo `
    /target:winexe `
    /platform:x64 `
    /optimize+ `
    /utf8output `
    /win32manifest:"$instDir\setup.manifest" `
    /win32icon:"$rootDir\app.ico" `
    /resource:"$rootDir\TurtleClean.exe,TurtleClean.exe" `
    /resource:"$rootDir\app.ico,app.ico" `
    /resource:"$rootDir\app_logo.png,app_logo.png" `
    /out:"$outSetup" `
    /reference:System.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    "$instDir\SetupForm.cs"

if ($LASTEXITCODE -ne 0) {
    throw "Installer build failed with exit code $LASTEXITCODE"
}
Write-Host "Installer built: $outSetup ($((Get-Item $outSetup).Length) bytes)"

$desktopDir = [Environment]::GetFolderPath("Desktop")
if (Test-Path $desktopDir) {
    $deskSetup = Join-Path $desktopDir "TurtleClean_Setup_v1.2.exe"
    try {
        Copy-Item -Path $outSetup -Destination $deskSetup -Force -ErrorAction Stop
        Write-Host "Synced installer to Desktop: $deskSetup"
    } catch {
        Write-Warning "Desktop installer sync skipped (file in use): $deskSetup"
    }
}
