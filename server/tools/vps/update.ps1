param(
    [string]$Repo = "C:\robot",
    [string]$Name = "RobotServer"
)
$ErrorActionPreference = "Stop"
function Restore-OldBuild([string]$Server, [string]$Name, [bool]$StartAfter) {
    $publish = Join-Path $Server "bin\publish"
    $old = Join-Path $Server "bin\publish-old"
    $failed = Join-Path $Server "bin\publish-failed"
    Stop-Service -Name $Name -Force -ErrorAction SilentlyContinue
    $restored = $false
    if (Test-Path $old) {
        if (Test-Path $failed) { Remove-Item $failed -Recurse -Force }
        if (Test-Path $publish) { Rename-Item -Path $publish -NewName "publish-failed" }
        Rename-Item -Path $old -NewName "publish"
        $restored = $true
    }
    $started = $true
    if ($StartAfter) {
        try { Start-Service -Name $Name -ErrorAction Stop } catch { $started = $false }
    }
    if ($restored -and $started) { return "da khoi phuc ban cu" }
    if ($restored) { return "da khoi phuc ban cu nhung service khong khoi dong duoc" }
    return "khong co ban cu de khoi phuc"
}
$server = Join-Path $Repo "server"
$secrets = Join-Path $server "secrets"
$publish = Join-Path $server "bin\publish"
$staging = Join-Path $server "bin\publish-new"
$old = Join-Path $server "bin\publish-old"
foreach ($file in "robot-key.txt", "app.txt") {
    $path = Join-Path $secrets $file
    if (-not (Test-Path $path)) { throw "Thieu file $path" }
    if (-not ((Get-Content $path) | Where-Object { $_.Trim().Length -gt 0 })) { throw "File $path rong" }
}
git -C $Repo pull --ff-only
if ($LASTEXITCODE -ne 0) { throw "git pull loi" }
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
dotnet publish (Join-Path $server "src\TranslatorProxy") -c Release -r win-x64 --self-contained -o $staging
if ($LASTEXITCODE -ne 0) { throw "dotnet publish loi, service chay tiep ban cu" }
Stop-Service -Name $Name -Force
try {
    if (Test-Path $old) { Remove-Item $old -Recurse -Force }
    if (Test-Path $publish) { Rename-Item -Path $publish -NewName "publish-old" }
    Rename-Item -Path $staging -NewName "publish"
    Start-Service -Name $Name
} catch {
    $result = Restore-OldBuild $server $Name $true
    throw "Cap nhat loi, $result`: $_"
}
if (Test-Path $old) { Remove-Item $old -Recurse -Force -ErrorAction Continue }
Get-Service -Name $Name
