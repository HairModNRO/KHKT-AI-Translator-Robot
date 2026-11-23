param(
    [string]$Repo = "C:\robot",
    [string]$Name = "RobotServer",
    [int]$Port = 14445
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
foreach ($file in "robot-key.txt", "app.txt", "openrouter.txt", "gemini.txt") {
    $path = Join-Path $secrets $file
    if (-not (Test-Path $path)) { throw "Thieu file $path" }
}
foreach ($file in "robot-key.txt", "app.txt") {
    $path = Join-Path $secrets $file
    if (-not ((Get-Content $path) | Where-Object { $_.Trim().Length -gt 0 })) { throw "File $path rong" }
}
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
dotnet publish (Join-Path $server "src\TranslatorProxy") -c Release -r win-x64 --self-contained -o $staging
if ($LASTEXITCODE -ne 0) { throw "dotnet publish loi, service hien co (neu co) giu nguyen" }
$old = Join-Path $server "bin\publish-old"
$existing = Get-Service -Name $Name -ErrorAction SilentlyContinue
if ($existing) { Stop-Service -Name $Name -Force }
try {
    if (Test-Path $old) { Remove-Item $old -Recurse -Force }
    if (Test-Path $publish) { Rename-Item -Path $publish -NewName "publish-old" }
    Rename-Item -Path $staging -NewName "publish"
} catch {
    $result = Restore-OldBuild $server $Name ([bool]$existing)
    throw "Doi thu muc publish loi, $result`: $_"
}
if ($existing) {
    sc.exe delete $Name | Out-Null
    Start-Sleep -Seconds 2
}
if (Test-Path $old) { Remove-Item $old -Recurse -Force -ErrorAction Continue }
$exe = Join-Path $publish "TranslatorProxy.exe"
$firebase = if (Test-Path (Join-Path $server "secrets\firebase.json")) { " --Firebase:Enabled=true" } else { "" }
$binPath = "$exe --Urls=http://0.0.0.0:$Port --OpenRouter:Enabled=true --Gemini:Enabled=true --History:Enabled=true$firebase"
New-Service -Name $Name -BinaryPathName $binPath -DisplayName "Robot phien dich server" -StartupType Automatic | Out-Null
sc.exe failure $Name reset= 86400 actions= restart/5000/restart/5000/restart/30000 | Out-Null
$rule = "Robot server TCP $Port"
if (-not (Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName $rule -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow | Out-Null
}
Start-Service -Name $Name
Get-Service -Name $Name
