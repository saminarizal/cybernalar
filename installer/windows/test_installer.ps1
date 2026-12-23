# Uji installer Windows di runner CI: pasang senyap per pengguna, cek berkas/pintasan/registri,
# jalankan aplikasi terpasang (smoke test + cek engine), uninstall (data dipertahankan), pasang ulang,
# lalu uninstall dengan /DELETEUSERDATA (data dihapus). Setiap langkah mencetak =====INSTALL-TEST.
param([Parameter(Mandatory)] [string] $Setup)
$ErrorActionPreference = 'Stop'

function Step([string] $name, [bool] $ok, [string] $detail = '') {
    $status = if ($ok) { 'LULUS' } else { 'GAGAL' }
    Write-Host "=====INSTALL-TEST $status $name $detail"
    if (-not $ok) { $script:failed = $true }
}

function Run([string] $exe, [string[]] $argv, [int] $timeoutSec = 180) {
    $out = Join-Path $env:RUNNER_TEMP ("out-" + [guid]::NewGuid() + ".txt")
    $p = Start-Process -FilePath $exe -ArgumentList $argv -PassThru -RedirectStandardOutput $out -NoNewWindow
    if (-not $p.WaitForExit($timeoutSec * 1000)) { $p.Kill(); return @{ Code = -1; Out = 'timeout' } }
    return @{ Code = $p.ExitCode; Out = (Get-Content $out -Raw -ErrorAction SilentlyContinue) }
}

$script:failed = $false
$appDir = Join-Path $env:LOCALAPPDATA 'Programs\CyberNalar'
$exe = Join-Path $appDir 'CyberNalar.exe'
$dataDir = Join-Path $env:LOCALAPPDATA 'CyberNalar'
$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'CyberNalar.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'CyberNalar.lnk'
$uninstKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F4B1C2E-9D3A-4E7B-8C21-5A0F3D9E7B14}_is1'
$log = Join-Path $env:RUNNER_TEMP 'setup.log'

Step 'data-awal-kosong' (-not (Test-Path $dataDir)) $dataDir

$r = Run $Setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CURRENTUSER', '/TASKS=desktopicon', "/LOG=$log") 600
Step 'pasang-senyap' ($r.Code -eq 0) "exit=$($r.Code)"
Step 'exe-terpasang' (Test-Path $exe) $exe
Step 'engine-terpasang' (Test-Path (Join-Path $appDir 'engine\python\python.exe'))
Step 'notices-terpasang' (Test-Path (Join-Path $appDir 'THIRD-PARTY-NOTICES.txt'))
Step 'pintasan-start-menu' (Test-Path $startMenu) $startMenu
Step 'pintasan-desktop' (Test-Path $desktop) $desktop
$reg = Get-ItemProperty $uninstKey -ErrorAction SilentlyContinue
Step 'registri-uninstall-hkcu' ($null -ne $reg) "$($reg.DisplayName) $($reg.DisplayVersion)"
Step 'tanpa-registri-hklm' (-not (Test-Path ($uninstKey -replace 'HKCU:', 'HKLM:')))
$ver = (Get-Item $exe).VersionInfo
Step 'metadata-versi-exe' ($ver.ProductVersion -like "$env:VERSION*") "ProductVersion=$($ver.ProductVersion)"

# Peluncuran pertama dari lokasi terpasang, dengan folder data bawaan (%LOCALAPPDATA%\CyberNalar).
$r = Run $exe @('--smoke-test')
Step 'smoke-test-terpasang' ($r.Code -eq 0) ("exit=$($r.Code) " + ($r.Out -replace '\s+', ' ').Trim())
Step 'folder-data-dibuat' (Test-Path (Join-Path $dataDir 'config')) $dataDir
$before = Get-ChildItem $appDir -Recurse -File | ForEach-Object { "$($_.FullName)|$($_.Length)" } | Sort-Object
$r = Run $exe @('--check-engine')
Step 'engine-terpasang-sehat' ($r.Code -eq 0) ("exit=$($r.Code) " + ($r.Out -replace '\s+', ' ').Trim())
$after = Get-ChildItem $appDir -Recurse -File | ForEach-Object { "$($_.FullName)|$($_.Length)" } | Sort-Object
$changed = Compare-Object $before $after
Step 'folder-app-tidak-berubah-saat-jalan' ($null -eq $changed) ("berubah: " + (($changed | Select-Object -First 5 | ForEach-Object InputObject) -join '; '))

$uninst = Join-Path $appDir 'unins000.exe'
$r = Run $uninst @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') 300
Start-Sleep -Seconds 5  # uninstaller menyalin dirinya ke folder sementara dan selesai setelah proses induk keluar
Step 'uninstall-senyap' ($r.Code -eq 0) "exit=$($r.Code)"
Step 'folder-app-dihapus' (-not (Test-Path $appDir)) $appDir
Step 'pintasan-dihapus' ((-not (Test-Path $startMenu)) -and (-not (Test-Path $desktop)))
Step 'registri-dihapus' (-not (Test-Path $uninstKey))
Step 'data-pengguna-dipertahankan' (Test-Path $dataDir) $dataDir

$r = Run $Setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CURRENTUSER') 600
Step 'pasang-ulang' ($r.Code -eq 0) "exit=$($r.Code)"
$r = Run $uninst @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/DELETEUSERDATA') 300
Start-Sleep -Seconds 5
Step 'uninstall-hapus-data' (($r.Code -eq 0) -and (-not (Test-Path $dataDir))) "exit=$($r.Code)"

if ($script:failed) { Get-Content $log -Tail 40; throw 'Uji installer gagal' }
