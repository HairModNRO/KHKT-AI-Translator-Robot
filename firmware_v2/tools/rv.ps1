$cli   = "C:\Users\ACER\tools\arduino-cli\arduino-cli.exe"
$fqbn  = "esp32:esp32:esp32s3:FlashSize=16M,PSRAM=opi,PartitionScheme=app3M_fat9M_16MB,CDCOnBoot=default"
$root  = Split-Path -Parent $PSScriptRoot
$build = "$root\.build"
$port  = ""
$baseFlags = "-DWEBSOCKETS_TCP_TIMEOUT=2000"

function Show-Ports { & $cli board list }

function Build-Sketch($name, $dir, $extra = "") {
  New-Item -ItemType Directory -Force $build | Out-Null
  $log = "$build\$name.log"
  $a = @("compile", "--fqbn", $fqbn, "--libraries", "$root\libraries", "--build-path", "$build\$name", "--warnings", "default",
         "--build-property", "compiler.cpp.extra_flags=$baseFlags $extra")
  $ErrorActionPreference = "Continue"
  & $cli @a $dir 2>&1 | ForEach-Object { "$_" } | Set-Content -Encoding utf8 $log
  $lines = Get-Content $log
  $ok = ($lines | Select-String "Sketch uses").Count -gt 0 -and ($lines | Select-String "error:").Count -eq 0
  "=== $name : " + $(if ($ok) { "BUILD OK" } else { "BUILD FAIL (xem $log)" })
  $lines | Select-String "Sketch uses|Global variables|error:" | ForEach-Object { $_.Line }
}

function Wait-Port($seconds = 1800) {
  if (-not $port) { throw "Dat `$port truoc, vi du `$port = 'COM5' (xem Show-Ports)" }
  $deadline = (Get-Date).AddSeconds($seconds)
  while ([System.IO.Ports.SerialPort]::GetPortNames() -notcontains $port) {
    if ((Get-Date) -gt $deadline) { throw "Khong thay $port sau $seconds giay" }
    Start-Sleep -Milliseconds 500
  }
}

function Flash-Sketch($name, $dir) {
  Wait-Port
  & $cli upload -p $port --fqbn $fqbn --input-dir "$build\$name" $dir
}

function Send-Serial($text, $seconds = 3) {
  Wait-Port
  uv run --quiet --with pyserial python -X utf8 "$root\tools\serial_send.py" $port $text $seconds
}

function Read-Serial($seconds, $saveTo = "") {
  Wait-Port
  $a = @("$root\tools\serial_log.py", $port, $seconds)
  if ($saveTo) { $a += $saveTo }
  uv run --quiet --with pyserial python -X utf8 @a
}
