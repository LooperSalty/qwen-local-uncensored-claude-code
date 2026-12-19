# Qwen local non censuré dans Claude Code (Windows)

Configuration complète pour faire tourner un modèle Qwen local, sans filtres, dans **Claude Code** :
le lanceur PowerShell, le serveur `llama.cpp`, les réglages Claude Code dédiés, et un second chemin
via le harnais `claude-code-local` (fork inclus).

Tout tourne en local : aucune clé API, rien n'est envoyé à Anthropic. Le modèle n'a pas de garde-fous :
utilisation sous ta responsabilité.

## Contenu du dépôt

```
.
├── qwen4-local/                  # lanceur principal (Claude Code -> llama-server local)
│   ├── start.ps1                 # lanceur : choix du projet, démarrage du modèle, ouverture de Claude Code
│   ├── serve.ps1                 # lance llama-server en arrière-plan, l'arrête quand la fenêtre se ferme
│   ├── common.ps1                # TOUS les réglages (chemins, modèle, contexte, threads, VRAM)
│   ├── bench.mjs                 # mesure vitesse de lecture / génération du serveur
│   ├── claude-config.example/    # config Claude Code dédiée (copiée dans claude-config/ au 1er lancement)
│   ├── model/                    # poids .gguf à déposer ici (non versionnés)
│   └── llama.cpp/                # binaires llama-server à déposer ici (non versionnés)
└── harness/                      # fork de claude-code-local (MIT) + modifications locales
    ├── claude-local.cmd          # lance Claude Code via le proxy local (ccl.py)
    └── portable/                 # ccl.py, portable_server.py : proxy Anthropic <-> llama.cpp
```

## Prérequis

- Windows 10/11, PowerShell 5.1 ou plus récent.
- GPU NVIDIA avec CUDA et RAM suffisante pour un modèle 35B en IQ4_XS (le modèle est partiellement
  déchargé sur le CPU grâce à `--fit`). Les réglages de `common.ps1` ont été mesurés sur une seule machine : à adapter.
- **Claude Code** (CLI) dans le PATH : `npm install -g @anthropic-ai/claude-code`.
- **llama.cpp** avec CUDA. Build de référence : `llama-server 1.1.1-dev (build 13171, commit 88405c1af)`.
  Le lanceur utilise des options récentes (`--lora`, `--fit`, `--fit-target`, `--load-mode`, `--lazy-mode`,
  `--cache-ram`) : vérifie avec `llama-server.exe --help` avant de lancer.
- Node.js (optionnel, pour `bench.mjs`).
- Python 3 (uniquement pour le harnais `harness/`).

## Modèle

| Fichier | Rôle | Taille approx. |
|---|---|---|
| `Qwen4-35B-A3B-Uncensored-AD-IQ4_XS-00001-of-00002.gguf` | modèle, 1re partie (llama.cpp charge ce fichier, il trouve la suite) | 22,6 Go |
| `Qwen4-35B-A3B-Uncensored-AD-IQ4_XS-00002-of-00002.gguf` | modèle, 2e partie | 12,8 Go |
| `Qwen4-35B-A3B-Uncensored-Repair-LoRA.gguf` | adaptateur LoRA (`--lora`) | 4 Mo |

Lien de téléchargement Hugging Face : `<LIEN HUGGING FACE A RENSEIGNER>`

Les poids ne sont pas dans ce dépôt (trop lourds). Dépose les trois fichiers dans `qwen4-local/model/`.

## Installation

1. Cloner le dépôt :
   ```powershell
   git clone https://github.com/LooperSalty/qwen-local-uncensored-claude-code.git
   cd qwen-local-uncensored-claude-code
   ```
2. Copier les binaires `llama-server.exe` (et les DLL CUDA associées) dans `qwen4-local\llama.cpp\`.
3. Télécharger les fichiers du modèle (voir ci-dessus) dans `qwen4-local\model\`.
4. Vérifier les chemins et réglages dans `qwen4-local\common.ps1` (`$ModelPath`, `$LoraPath`, `$ContextSize`,
   `-t`/`-tb` pour les threads CPU, `$VramMargeMo`).

## Lancement

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\qwen4-local\start.ps1
```

Le lanceur demande le dossier du projet (glisser-déposer ou Entrée pour le dernier utilisé), démarre
`llama-server` sur `http://127.0.0.1:8099`, attend que le modèle réponde, puis lance `claude --model qwen4-35b-local`.
À la fermeture de la fenêtre, le serveur s'arrête et libère la VRAM.

Pour un raccourci Bureau, cible :
`wt.exe -w new --title "Qwen4 local" powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "<chemin du dépôt>\qwen4-local\start.ps1"`

Mesure de vitesse (serveur déjà lancé) : `node qwen4-local\bench.mjs 8099`

### Config Claude Code

Au premier lancement, `qwen4-local\claude-config.example\` est copié dans `qwen4-local\claude-config\`, qui
devient le `CLAUDE_CONFIG_DIR` de la session. Ta configuration Claude Code habituelle n'est pas touchée.

Le fichier `settings.json` du modèle local passe les permissions en `bypassPermissions` (aucune confirmation
pour les outils). À n'utiliser que dans des dossiers de confiance : modifie-le si tu veux garder les confirmations.

Variables posées par `start.ps1` : `ANTHROPIC_BASE_URL` pointe sur le serveur local, `ANTHROPIC_API_KEY` est retiré
de l'environnement, limite de sortie fixée à 24000 tokens, taille de contexte annoncée à 131072 tokens (`$ContextSize`).

## Harnais `harness/` (claude-code-local)

`harness/` est le fork de [nicedreamzapp/claude-code-local](https://github.com/nicedreamzapp/claude-code-local)
(licence MIT, copyright Matt Macosko, voir `harness/LICENSE`). Il lance un proxy Anthropic devant `llama-server`
puis Claude Code, avec les mêmes outils. Le proxy est sur le port 4000 et `llama-server` sur le port 8080 par défaut.

```bat
harness\claude-local.cmd
```

Documentation complète du harnais : `harness\README.md`. Les modifications locales (commit séparé dans l'historique) :

- `ccl.py` : variable `CCL_CONTEXT_LENGTH` transmise au proxy, sortie de Claude limitée à 2048 tokens,
  lancement de Claude Code avec `--bare --setting-sources ""` (plugins et hooks globaux désactivés pour garder le petit contexte),
  log du serveur dans `local-server.log` (dossier de données du harnais, variable `CCL_HOME`) au lieu du terminal.
- `portable_server.py` : traitement spécifique aux requêtes de compaction, avec budget de tokens calculé sur le contexte.
- `claude-local.cmd` : chemin relatif au script.

Le lanceur `qwen4-local` n'utilise pas le proxy : il pointe Claude Code directement sur `llama-server`.

## Dépannage

- « Le modèle ne répond pas après 600 s » : vérifie `qwen4-local\logs\server.err.log`.
- Erreur 500 côté Claude Code : le template Jinja refuse certains blocs ; `ENABLE_TOOL_SEARCH=false` est déjà posé.
- Cache de prompt perdu à chaque tour : `CLAUDE_CODE_ATTRIBUTION_HEADER=0` est déjà posé.
- Mémoire GPU saturée : augmente `$VramMargeMo` ou réduis `$ContextSize` dans `common.ps1`.

## Licences

- `harness/` : MIT, voir `harness/LICENSE`.
- `qwen4-local/` : scripts et configuration de ce dépôt.
- Les poids du modèle ont leur propre licence : consulte la page Hugging Face avant usage.
