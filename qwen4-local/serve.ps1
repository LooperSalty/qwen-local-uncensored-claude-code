# Lancé en arrière-plan par start.ps1 : fait tourner llama-server tant qu'une
# fenêtre du lanceur est ouverte, puis l'arrête pour libérer la VRAM et la RAM.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')

$server = Start-Process $ServerExe -ArgumentList $ServerArgs -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput $LogFile -RedirectStandardError $ErrFile
try {
    while (-not $server.HasExited -and @(Get-LiveSession).Count -gt 0) { Start-Sleep -Seconds 3 }
} finally {
    if (-not $server.HasExited) { $server.Kill() }
}
