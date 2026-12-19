# Réglages partagés par le lanceur et le serveur. C'est le seul fichier à modifier.
$Root        = $PSScriptRoot
$ServerExe   = Join-Path $Root 'llama.cpp\llama-server.exe'
$ModelPath   = Join-Path $Root 'model\Qwen4-35B-A3B-Uncensored-AD-IQ4_XS-00001-of-00002.gguf'
$LoraPath    = Join-Path $Root 'model\Qwen4-35B-A3B-Uncensored-Repair-LoRA.gguf'
$SessionsDir = Join-Path $Root 'sessions'
$LogFile     = Join-Path $Root 'logs\server.log'
$ErrFile     = Join-Path $Root 'logs\server.err.log'
$LastDirFile = Join-Path $Root 'last-project.txt'
$ConfigDir   = Join-Path $Root 'claude-config'
$ModelAlias  = 'qwen4-35b-local'
$Port        = 8099
$BaseUrl     = "http://127.0.0.1:$Port"
$ContextSize = 131072
$VramMargeMo = 768      # VRAM laissée libre pour Windows
$StartTimeoutSec = 600

$ServerArgs = @(
    '-m', $ModelPath, '--lora', $LoraPath, '--alias', $ModelAlias,
    '--host', '127.0.0.1', '--port', $Port,
    '-c', $ContextSize, '-np', '1', '--cache-ram', '4096',
    '--fit', 'on', '--fit-target', $VramMargeMo,
    '-b', '4096', '-ub', '4096', '-t', '8', '-tb', '16',   # réglage mesuré : lecture du contexte x4,8
    '--load-mode', 'mmap', '--lazy-mode', 'on',
    '--jinja', '--temp', '0.35', '--top-k', '20', '--top-p', '0.9', '--min-p', '0'
)

function Test-ServerReady {
    try { (Invoke-RestMethod "$BaseUrl/health" -TimeoutSec 2).status -eq 'ok' } catch { $false }
}

# PID des fenêtres du lanceur encore ouvertes (les fichiers périmés sont ignorés).
function Get-LiveSession {
    Get-ChildItem $SessionsDir -Filter '*.pid' -ErrorAction SilentlyContinue | Where-Object {
        $p = Get-Process -Id ([int]$_.BaseName) -ErrorAction SilentlyContinue
        $p -and $p.ProcessName -match '^(powershell|pwsh)$'
    }
}
