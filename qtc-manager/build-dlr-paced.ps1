$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$upstream = Join-Path $env:RUNNER_TEMP 'dlr-upstream'
$commit = '6d40215d6e070c3022e8abc7380e5b969b98e7ad'
git clone --no-checkout https://github.com/gacanga/crypto-connection-miner.git $upstream
if ($LASTEXITCODE -ne 0) { throw 'Clone failed' }
git -C $upstream checkout --detach $commit
if ($LASTEXITCODE -ne 0 -or (git -C $upstream rev-parse HEAD) -ne $commit) { throw 'Pinned source checkout failed' }
$path = Join-Path $upstream 'gpu/gostminer.cu'
$code = [IO.File]::ReadAllText($path)
# Preserve CRLF/LF via normalization before exact patch.
$code = $code.Replace("`r", '')
$begin = $code.IndexOf('static bool ting_gpu_mine(int gpu, int slot)')
$end = $code.IndexOf('static void ting_gpu_thread(int gpu, int slot)', $begin)
if ($begin -lt 0 -or $end -le $begin) { throw 'Ting source boundaries not found' }
$segment = $code.Substring($begin,$end-$begin)
$needle = 'ting_submit_share(gpu, w, nonce, id);' + "`n`t`t`t}" 
if ($segment.IndexOf($needle) -lt 0 -or $segment.IndexOf($needle) -ne $segment.LastIndexOf($needle)) { throw 'Expected unique Ting share submit anchor' }
$patch = @'
ting_submit_share(gpu, w, nonce, id);
			}
			/* HyperSearch modification: throttle completed CUDA batches, not the socket or CPU verifier.
			 * Default 55%; bounded local control file is refreshed between batches.
			 * No nonce/target/share changes. Benchmark remains unchanged. */
			if (!bench && !g_quit) {
				int duty = 55;
				FILE *f = fopen("hs-duty.txt", "r");
				if (f) {
					int read_duty = 0;
					if (fscanf(f, "%d", &read_duty) == 1 && read_duty >= 30 && read_duty <= 75)
						duty = read_duty;
					fclose(f);
				}
				const double pause_ms = ms * (100.0 - duty) / duty;
				const unsigned pause = (unsigned)(pause_ms > 1000.0 ? 1000.0 : pause_ms);
				if (pause > 0) sleep_ms(pause);
			}
'@
$patch = $patch.Replace("`r",'').TrimEnd()
$segment = $segment.Replace($needle,$patch)
$code = $code.Substring(0,$begin) + $segment + $code.Substring($end)
[IO.File]::WriteAllText($path,$code,[Text.UTF8Encoding]::new($false))
Copy-Item $PSCommandPath (Join-Path $upstream 'HYPERSEARCH-build-dlr-paced.ps1')
@'
HyperSearch modified Crypto Connection Miner, GPL-3.0.
Upstream commit 6d40215d6e070c3022e8abc7380e5b969b98e7ad.
Modification: Ting GPU batch pacing via hs-duty.txt (30-75 percent, default 55).
Build on Windows with CUDA 12.9 and Visual Studio 2022: set GM_ARCHS=-arch=sm_86; run windows\build_miner.bat dev\crypto-connection-miner.exe.
See COPYING.txt, LICENSE, NOTICE.txt and upstream source. No warranty.
'@ | Set-Content (Join-Path $upstream 'HYPERSEARCH-MODIFICATIONS.txt') -Encoding utf8
git -C $upstream add gpu/gostminer.cu HYPERSEARCH-build-dlr-paced.ps1 HYPERSEARCH-MODIFICATIONS.txt
if ($LASTEXITCODE -ne 0) { throw 'Source staging failed' }
$tree = git -C $upstream write-tree
if ($LASTEXITCODE -ne 0) { throw 'Source tree failed' }
New-Item -ItemType Directory -Force "$root/dist" | Out-Null
git -C $upstream archive --format=zip --output="$root/dist/DLR-Smooth-Source.zip" $tree
if ($LASTEXITCODE -ne 0) { throw 'Source archive failed' }
$env:GM_ARCHS = '-arch=sm_86'
$env:CUDA_PATH_V12_9 = $env:CUDA_PATH
Push-Location $upstream
try {
  cmd /c 'windows\build_miner.bat dev\crypto-connection-miner.exe'
  if (Test-Path 'logs/build_miner.log') { Get-Content 'logs/build_miner.log' -Tail 80 }
  if ($LASTEXITCODE -ne 0 -or !(Test-Path 'dev/crypto-connection-miner.exe')) { throw 'CUDA build failed' }
  New-Item -ItemType Directory -Force "$PSScriptRoot/dlr-paced" | Out-Null
  Copy-Item 'dev/crypto-connection-miner.exe' "$PSScriptRoot/dlr-paced/crypto-connection-miner.exe"
} finally { Pop-Location }
Get-FileHash "$PSScriptRoot/dlr-paced/crypto-connection-miner.exe" -Algorithm SHA256
