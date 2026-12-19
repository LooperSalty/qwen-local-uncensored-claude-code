# Démarre Qwen4 35B en local, puis ouvre Claude Code branché dessus.
param([string]$Project, [Parameter(ValueFromRemainingArguments)][string[]]$ClaudeArgs)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Host.UI.RawUI.WindowTitle = 'Qwen4 35B local - Claude Code'

function Select-Project {
    $last = if (Test-Path $LastDirFile) { (Get-Content $LastDirFile -Encoding UTF8 -TotalCount 1) } else { '' }
    if (-not $last -or -not (Test-Path -LiteralPath $last)) { $last = [Environment]::GetFolderPath('Desktop') }
    while ($true) {
        Write-Host "`nDossier du projet (glisse-le ici, ou Entrée pour : $last)" -ForegroundColor Cyan
        $answer = (Read-Host '>').Trim().Trim('"', "'")
        if (-not $answer) { return $last }
        if (Test-Path -LiteralPath $answer -PathType Container) { return (Resolve-Path -LiteralPath $answer).ProviderPath }
        Write-Host "Dossier introuvable : $answer" -ForegroundColor Yellow
    }
}

function Start-Server {
    if (Test-ServerReady) { Write-Host 'Modèle déjà chargé.' -ForegroundColor Green; return }
    $watch = Start-Process powershell.exe -WindowStyle Hidden -PassThru -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$(Join-Path $Root 'serve.ps1')`"")
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-ServerReady)) {
        if ($watch.HasExited) { throw "Le serveur s'est arrêté au démarrage. Détails : $ErrFile" }
        if ($clock.Elapsed.TotalSeconds -gt $StartTimeoutSec) { throw "Le modèle ne répond pas après $StartTimeoutSec s. Détails : $ErrFile" }
        Write-Host ("`rChargement du modèle... {0:n0} s " -f $clock.Elapsed.TotalSeconds) -NoNewline
        Start-Sleep -Milliseconds 700
    }
    Write-Host ("`rModèle prêt en {0:n0} s.            " -f $clock.Elapsed.TotalSeconds) -ForegroundColor Green
}

function Set-ClaudeEnvironment {
    Remove-Item Env:ANTHROPIC_API_KEY -ErrorAction SilentlyContinue
    $vars = @{
        ANTHROPIC_BASE_URL = $BaseUrl
        ANTHROPIC_AUTH_TOKEN = 'local'
        CLAUDE_CONFIG_DIR = $ConfigDir      # config à part : ton Claude Code habituel n'est pas touché
        CLAUDE_CODE_SUBAGENT_MODEL = $ModelAlias
        CLAUDE_CODE_MAX_CONTEXT_TOKENS = "$ContextSize"  # sinon Claude Code suppose 1 million de tokens et la session déborde
        CLAUDE_CODE_MAX_OUTPUT_TOKENS = '24000'
        ENABLE_TOOL_SEARCH = 'false'          # sinon Claude Code envoie des blocs tool_reference que le template Jinja refuse (erreur 500)
        CLAUDE_CODE_ATTRIBUTION_HEADER = '0' # sinon le cache de prompt est perdu à chaque tour
        CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC = '1'
        API_TIMEOUT_MS = '3000000'
    }
    foreach ($tier in 'OPUS', 'SONNET', 'HAIKU', 'FABLE') { $vars["ANTHROPIC_DEFAULT_${tier}_MODEL"] = $ModelAlias }
    foreach ($name in $vars.Keys) { Set-Item "Env:$name" $vars[$name] }
}

$sessionFile = Join-Path $SessionsDir "$PID.pid"
$failed = $false
try {
    if (-not $Project) { $Project = Select-Project }
    if (-not (Test-Path -LiteralPath $Project -PathType Container)) { throw "Dossier introuvable : $Project" }
    Set-Content $LastDirFile $Project -Encoding UTF8
    New-Item -ItemType File $sessionFile -Force | Out-Null
    Start-Server
    if (-not (Test-Path $ConfigDir)) { Copy-Item -Recurse (Join-Path $Root 'claude-config.example') $ConfigDir }  # 1er lancement : config dédiée au modèle local
    Set-ClaudeEnvironment
    Set-Location -LiteralPath $Project
    & claude --model $ModelAlias @ClaudeArgs
} catch {
    $failed = $true
    Write-Host "`n$($_.Exception.Message)" -ForegroundColor Red
} finally {
    Remove-Item $sessionFile -ErrorAction SilentlyContinue
}
if ($failed) { Read-Host 'Entrée pour fermer'; exit 1 }
