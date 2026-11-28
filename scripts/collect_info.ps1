$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root 'results'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$out = Join-Path $outDir 'hardware.txt'
$lines = @('Qubic HyperSearch - hardware report', (Get-Date -Format o))
$lines += (Get-CimInstance Win32_Processor | Select-Object Name,NumberOfCores,NumberOfLogicalProcessors | Format-List | Out-String)
$lines += (Get-CimInstance Win32_ComputerSystem | Select-Object TotalPhysicalMemory | Format-List | Out-String)
$lines += (Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion | Format-List | Out-String)
$nv = Get-Command nvidia-smi -ErrorAction SilentlyContinue
if ($nv) {
  $lines += (& $nv.Source '--query-gpu=name,driver_version,memory.total,temperature.gpu,power.limit' '--format=csv' 2>&1 | Out-String)
} else { $lines += 'nvidia-smi not found.' }
$lines | Set-Content -Path $out -Encoding UTF8
Write-Host "Report saved: $out"
