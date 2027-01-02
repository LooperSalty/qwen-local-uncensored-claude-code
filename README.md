# Qwen Local pour Windows

L’application installe un modèle local et le relie à Claude Code via le harnais `claude-code-local`.
La discussion dans le navigateur reste disponible séparément.
Elle propose dix modèles, dont [Qwen4 35B Uncensored avec Repair LoRA](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF).
Cette variante communautaire de [Qwen4](https://huggingface.co/Qwen/Qwen4-35B-A3B) peut encore refuser des requêtes.

## Utiliser l’application

[Télécharger QwenLocal.exe pour Windows x64](https://github.com/LooperSalty/qwen-local-uncensored-claude-code/releases/download/v1.2.0/QwenLocal.exe)

Windows 10 ou 11 x64 avec .NET Framework 4.8 et un pilote graphique récent. L’EXE est non signé.
Pour le mode code, prévois WinGet ou installe au préalable Python 3.10+ et [Claude Code natif](https://code.claude.com/docs/en/setup).

### Mettre à jour un modèle déjà installé

1. Ferme l’ancien lanceur et ouvre le nouvel EXE. Vérifie le modèle détecté. Si les poids sont sur un autre disque, sélectionne le dossier QwenLocal avec **Parcourir…**.
2. Pour un modèle stocké ailleurs, clique sur **Choisir un fichier GGUF…** et sélectionne le fichier principal. Garde les trois fichiers Qwen4 ensemble.
3. Clique sur **Mettre à jour le harnais Claude Code**. Le lanceur vérifie les poids du catalogue, installe le moteur et les dépendances manquantes, puis actualise le harnais et le raccourci sans charger le modèle.
4. Clique sur **Coder avec Claude Code** pour choisir un projet ou ferme la fenêtre et utilise **Code with Local AI** sur le Bureau.

La mise à jour conserve les poids et la configuration habituelle de Claude Code. Les modèles du catalogue sont contrôlés par SHA-256. Pour un modèle externe, le lanceur vérifie uniquement la signature de format GGUF et utilise directement le fichier choisi. Choisis un modèle de conversation de confiance, en un seul fichier, compatible avec llama.cpp et un contexte de 8 192 tokens. Un adaptateur ou un projecteur d’image seul ne suffit pas.

Pour préparer le terminal depuis PowerShell sans lancer de session, utilise `.\QwenLocal.exe --install-code` avec le modèle détecté ou fournis un chemin explicite.

```powershell
$p = Start-Process .\QwenLocal.exe -ArgumentList '--install-code "D:\Mes IA\modele.gguf"' -Wait -PassThru
$p.ExitCode  # 0 en cas de succès
```

### Première installation

1. Ouvre **QwenLocal.exe**. Choisis l’accélération, un modèle avec au moins 8 192 tokens de contexte et un dossier d’installation.
2. Clique sur **Installer et coder avec Claude Code** ou **Coder avec Claude Code**, puis sélectionne le dossier de ton projet.
3. Le lanceur installe les dépendances manquantes via WinGet (`Python.Python.3.12` et `Anthropic.ClaudeCode`), vérifie le moteur et les poids en SHA-256, puis ouvre Claude Code dans ton projet.
4. Garde la fenêtre Qwen Local ouverte pendant la session. Au prochain lancement, utilise **Code with Local AI** sur le Bureau pour choisir directement ton projet avec le dernier modèle de code. Annule le choix du projet pour changer de modèle.

Le raccourci pointe vers `%LOCALAPPDATA%\QwenLocal\QwenLocal.exe --code`. Tu peux déplacer le fichier téléchargé après installation.
Le lanceur extrait les modules Python et leur licence dans `%LOCALAPPDATA%\QwenLocal\harness`.
Il enregistre le choix du mode code dans `coding.txt`, indépendamment de la discussion web.

### Fonctionnement du harnais

Claude Code appelle le proxy Anthropic local sur un port libre. Le proxy traduit les messages et les appels d’outils pour le serveur llama.cpp.
Le lanceur utilise une configuration Claude Code séparée, conserve les confirmations d’outils et démarre en [mode minimal](https://code.claude.com/docs/en/cli-reference) (`--bare --setting-sources ""`).
La limite de réponse est de 2 048 tokens. La fiabilité des outils dépend du modèle.
Le calcul est local. Le téléchargement des logiciels et des poids nécessite Internet et les commandes exécutées dans ton projet peuvent accéder au réseau.

### Discussion web

Clique sur **Discussion web** pour ouvrir le navigateur sans installer Python ni Claude Code. Les dix modèles sont disponibles dans ce mode.
Le serveur écoute sur `127.0.0.1`, sur le port 8099 ou un port libre si celui-ci est utilisé.
L’adresse de l’API compatible OpenAI est affichée dans la fenêtre. **Arrêter** libère la mémoire et permet de changer de modèle.
Fermer la fenêtre arrête aussi le serveur. Les téléchargements interrompus reprennent au lancement suivant.

Les moteurs et les modèles sont enregistrés dans `%LOCALAPPDATA%\QwenLocal` par défaut.
Le choix du dossier et du modèle reste dans `%LOCALAPPDATA%\QwenLocal\selection.txt`.
Les trois fichiers Qwen4 déjà présents dans `%USERPROFILE%\AI\qwen4-local\model` ou dans `qwen4-local\model` à côté de l’EXE sont réutilisés si leurs tailles et empreintes correspondent.
Les poids restent sur le disque après l’arrêt. Pour les retirer, ferme l’application puis supprime le sous-dossier correspondant dans `models`.

## Choix automatique

L’application retrouve le dernier modèle compatible installé. À défaut, elle privilégie Qwen4 puis les autres modèles locaux du catalogue.
Sinon, **Choix automatique** propose le dernier modèle du tableau compatible avec le budget mémoire et l’espace disque estimés.
Le budget additionne la RAM disponible et la VRAM dédiée estimée, avec des réserves pour Windows et le pilote.
La mémoire réellement utilisable dépend des logiciels ouverts et de la carte. Si le serveur échoue, consulte `server.log` et essaie un modèle plus petit.

| Modèle | Poids en Go | Budget estimé en Gio | Contexte en tokens |
|---|---:|---:|---:|
| [Qwen2.5 Coder 0,5B](https://huggingface.co/Qwen/Qwen2.5-Coder-0.5B-Instruct-GGUF) | 0,49 | 1 | 2 048 |
| [Qwen2.5 Coder 1,5B](https://huggingface.co/Qwen/Qwen2.5-Coder-1.5B-Instruct-GGUF) | 1,12 | 3 | 4 096 |
| [Qwen2.5 Coder 3B](https://huggingface.co/Qwen/Qwen2.5-Coder-3B-Instruct-GGUF) | 2,10 | 5 | 8 192 |
| [Qwen2.5 Coder 7B](https://huggingface.co/Qwen/Qwen2.5-Coder-7B-Instruct-GGUF) | 4,68 | 8 | 8 192 |
| [Qwen2.5 Coder 14B](https://huggingface.co/Qwen/Qwen2.5-Coder-14B-Instruct-GGUF) | 8,99 | 13 | 8 192 |
| [DeepSeek Coder V2 Lite](https://huggingface.co/bartowski/DeepSeek-Coder-V2-Lite-Instruct-GGUF) | 10,36 | 15 | 8 192 |
| [Devstral Small 2](https://huggingface.co/unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF) | 14,33 | 20 | 16 384 |
| [Qwen3 Coder 30B](https://huggingface.co/unsloth/Qwen3-Coder-30B-A3B-Instruct-GGUF) | 18,56 | 24 | 16 384 |
| [Qwen4 35B Uncensored AD-IQ4_XS + LoRA](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF/tree/dbc6fe05b1d4f517c2a7f166f092b7ff91c844fd) | 35,43 | 39 | 32 768 |
| [Qwen3 Coder Next 80B](https://huggingface.co/unsloth/Qwen3-Coder-Next-GGUF) | 48,53 | 57 | 32 768 |

Ajoute le moteur [llama.cpp b13171](https://github.com/ggml-org/llama.cpp/releases/tag/b13171) et la place pour décompresser ses archives.
Les liens, tailles et empreintes sont dans [Catalog.cs](installer/Catalog.cs). Consulte la licence de chaque modèle sur sa fiche.

## Compilation et tests

Avec le [SDK .NET 8 ou plus récent](https://dotnet.microsoft.com/download), lance `.\installer\build.ps1` depuis la racine pour reconstruire `QwenLocal.exe`.
Les scripts du harnais et sa licence sont incorporés à l’EXE pendant la compilation.

Pour vérifier le catalogue, les règles de sélection et les arguments du serveur, lance les tests locaux.

```powershell
.\installer\build.ps1 -Tests
.\installer\Tests.exe
```

Pour tester la lecture réelle d’un fichier temporaire par Claude Code, démarre un modèle dans **Discussion web**, puis adapte le port et l’identifiant du modèle dans cette commande.

```powershell
.\installer\Tests.exe harness http://127.0.0.1:8099 qwen4-35b-local
```

## Lancement manuel avec PowerShell et Claude Code

## Contenu du dépôt

```
.
├── qwen4-local/                  # lanceur manuel (Claude Code -> llama-server local)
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

### Prérequis du lanceur PowerShell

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

[Télécharger les trois fichiers chez AtomicChat](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF/tree/dbc6fe05b1d4f517c2a7f166f092b7ff91c844fd)

Les poids ne sont pas dans ce dépôt (trop lourds). Dépose les trois fichiers dans `qwen4-local/model/`.

## Installation manuelle de Qwen4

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
puis Claude Code, avec les mêmes outils. Avec le script manuel, le proxy est sur le port 4000 et `llama-server` sur le port 8080 par défaut.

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
