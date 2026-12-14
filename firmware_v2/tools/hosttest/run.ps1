$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$src = "$root\libraries\robotv2\src"
$exe = "$root\.build\host_test.exe"
New-Item -ItemType Directory -Force "$root\.build" | Out-Null
foreach ($fpu in "", "-msse2 -mfpmath=sse") {
  "=== g++ $fpu"
  & g++ -std=c++14 -O1 -static $fpu.Split(" ", [StringSplitOptions]::RemoveEmptyEntries) -I $PSScriptRoot -I $src `
    "$PSScriptRoot\host_test.cpp" "$src\rv_selftest.cpp" "$src\rv_touch.cpp" "$src\rv_battery.cpp" -o $exe
  if ($LASTEXITCODE -ne 0) { exit 1 }
  & $exe
  if ($LASTEXITCODE -ne 0) { exit 1 }
}
