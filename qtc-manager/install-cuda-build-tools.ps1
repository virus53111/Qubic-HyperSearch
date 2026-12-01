$ErrorActionPreference='Stop'
# Fixed official manifest: https://developer.download.nvidia.com/compute/cuda/redist/redistrib_12.9.1.json
$base='https://developer.download.nvidia.com/compute/cuda/redist/'
$parts=@(
  @{path='cuda_nvcc/windows-x86_64/cuda_nvcc-windows-x86_64-12.9.86-archive.zip';sha='227b109663b5e57d2718bcabb24a4ba0d9d4e52d958e327dc476f7c28691be85';size=126917884},
  @{path='cuda_cudart/windows-x86_64/cuda_cudart-windows-x86_64-12.9.79-archive.zip';sha='179e9c43b0735ffe67207b3da556eb5a0c50f3047961882b7657d3b822d34ef8';size=3521238},
  @{path='cuda_cccl/windows-x86_64/cuda_cccl-windows-x86_64-12.9.27-archive.zip';sha='17aaa7c6b8f94a417d8f3261780b7e34b9cbdfab7513bce86768623b06aa28b5';size=3127658}
)
$target=Join-Path $env:RUNNER_TEMP 'cuda-12.9'
New-Item -ItemType Directory -Force $target | Out-Null
$i=0
foreach($part in $parts){
 $i++
 $zip=Join-Path $env:RUNNER_TEMP "cuda-part-$i.zip"
 $folder=Join-Path $env:RUNNER_TEMP "cuda-part-$i"
 Invoke-WebRequest -Uri ($base+$part.path) -OutFile $zip
 if((Get-Item $zip).Length -ne $part.size -or (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant() -ne $part.sha){throw 'NVIDIA archive integrity failure'}
 Expand-Archive -Path $zip -DestinationPath $folder
 $roots=@(Get-ChildItem $folder -Directory)
 if($roots.Count -ne 1){throw 'Unexpected NVIDIA archive layout'}
 robocopy $roots[0].FullName $target /E /NFL /NDL /NJH /NJS /NP
 if($LASTEXITCODE -ge 8){throw 'CUDA merge failed'}
}
if(!(Test-Path "$target/bin/nvcc.exe") -or !(Test-Path "$target/include/cuda_runtime.h") -or !(Test-Path "$target/lib/x64/cudart_static.lib")){throw 'CUDA toolkit incomplete'}
& "$target/bin/nvcc.exe" --version
if($LASTEXITCODE -ne 0){throw 'nvcc validation failed'}
"CUDA_PATH=$target" | Out-File -FilePath $env:GITHUB_ENV -Encoding utf8 -Append
"$target/bin" | Out-File -FilePath $env:GITHUB_PATH -Encoding utf8 -Append
