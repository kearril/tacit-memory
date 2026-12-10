<div align="center">
  <img src="docs/images/logo.png" width="88" alt="TacitMemory" />
  <h1>TacitMemory</h1>
  <p>A client-agnostic, white-box personal memory system for AI coding agents, shared across clients and machines. Stored as plain Markdown and redacted JSONL in two local Git repositories, driven through a lightweight CLI and managed context blocks on macOS, Windows, and Linux.</p>
  <p>
    <a href="https://github.com/kearril/tacit-memory/releases"><img src="https://img.shields.io/github/v/release/kearril/tacit-memory?include_prereleases&label=version&color=4C566A" alt="Version" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/license-Apache--2.0-5E81AC" alt="License" /></a>
    <img src="https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white" alt=".NET 11" />
    <img src="https://img.shields.io/badge/Bun-Web_UI-14151a?logo=bun&logoColor=fbf0df" alt="Bun" />
    <img src="https://img.shields.io/badge/CLI-Git%20Backed-2E3440" alt="CLI + Git" />
    <img src="https://img.shields.io/badge/platform-macOS%20%7C%20Windows%20%7C%20Linux-434C5E" alt="Platforms" />
  </p>
  <p>
    <strong>English</strong> · <a href="README.zh-CN.md">简体中文</a>
  </p>
</div>

![TacitMemory Today](docs/images/today.png)

> **Upgrading from v1?** v2 is a major architectural release (pure CLI + managed blocks, dual Git repositories, two auxiliary models, no MCP or built-in Skills). See [`docs/migration-v2.md`](docs/migration-v2.md) for the step-by-step migration guide.

## Why TacitMemory

**Your memory belongs to you, not to a single vendor or client.**

When working across multiple AI coding clients and machines, vendor-hosted or client-private memory traps your rules, decisions, and ongoing context inside silos. TacitMemory gives every agent one local, white-box memory layer:

- **White-box dual Git repositories**: Curated long-term memory lives as plain Markdown in `memory/`; normalized, redacted primary session transcripts live as JSONL in `raw/`. Every write is an atomic Git commit, and the local SQLite FTS5 + vector index (`cache/index.db`) is a disposable cache that can be rebuilt at any time.
- **Zero protocol glue — pure CLI + managed blocks**: Each configured client receives a filtered `<!-- tacit:begin ... -->` block in its own global context file (leaving everything outside untouched). Agents read and write on demand through the `tacit` CLI (`tacit search`, `tacit page`, `tacit ws`, `tacit rules`, `tacit raw`) with zero MCP schema bloat and zero client Skill symlinks.
- **Main-session judgment, server-side guardrails**: No background generative LLM ever rewrites your notes behind your back. The main-session agent decides what to record, update, or supersede; the local service enforces hard credential blocking, a 1-step duplicate gatekeeper, atomic commits, indexing, and background Git sync.
- **Two-layer hybrid retrieval with single-shot decision gating**: Queries fuse full-text BM25 and SIMD vector search across both curated Pages (with `supersedes` and `[[slug]]` graph expansion) and raw Transcripts, then pass up to 16 full chunks plus a `none` option to a probability-based decision model in one call—yielding clean abstention without maintaining a separate reranker.
- **Automatic multi-client transcript capture**: Captures primary sessions from Claude Code, Oh My Pi (`omp`), and Antigravity (`agy`) in the background, extracting native titles, short tool intents, and redacted dialog while skipping subagent logs, thinking traces, and noisy probes.
- **Paper-desk Web UI**: Browse your day on a daylight activity ruler, approve or reject staged rule candidates, inspect persona rules, workstreams, pages, transcripts, and live search results, and configure models/clients directly in the browser—rendered on a hand-drawn paper surface with an optional WebGL2 tactile paper engine.

## Installation

Only **`git`** on `PATH` is required at runtime. All release archives are **self-contained binaries** (no .NET 11 runtime or Bun needed) covering `osx-arm64`, `win-x64`, `linux-x64`, and `linux-arm64`.

### Option 1: Let Your AI Agent Install & Configure It

If you already use an AI coding agent with shell access, send it this prompt:

```text
Please read https://github.com/kearril/tacit-memory, install and initialize TacitMemory on this machine, configure `tacit serve` to run in the background, and help me finish setting up my clients, auxiliary models, and optional multi-machine Git remotes. Ask me before choosing model endpoints or remote repository URLs.
```

### Option 2: Package Manager or Manual Install

**Homebrew (macOS Apple Silicon / Linux x64 / Linux ARM64)**

```bash
brew install kearril/tap/tacit
# Upgrade (stop `tacit serve` first)
brew upgrade kearril/tap/tacit
```

**Scoop (Windows x64)**

```powershell
scoop bucket add kearril https://github.com/kearril/scoop-bucket
scoop install tacit
# Upgrade (stop `tacit serve` first)
scoop update tacit
```

<details>
<summary>Manual archive download / Build from source</summary>

**Manual download**: Grab the archive for your platform from [GitHub Releases](https://github.com/kearril/tacit-memory/releases), verify its `.sha256` checksum (or `gh attestation verify <archive> --repo kearril/tacit-memory`), extract into an empty directory, and add `tacit` to `PATH`:

```bash
mkdir -p <install-dir> && tar -xzf tacit-<version>-osx-arm64.tar.gz -C <install-dir>
ln -s <install-dir>/tacit ~/.local/bin/tacit
```

**Build from source** (requires .NET 11 SDK and Bun):

```bash
dotnet publish src/TacitMemory.Cli -c Release -o <install-dir>
```

See [`docs/operations.md`](docs/operations.md) for self-contained trimmed packaging or skipping the Web UI build.

</details>

## Quick Start

1. **Initialize the dual Git repositories and config**

   ```bash
   tacit init
   # Or clone existing private remotes on another machine:
   # tacit init --memory-remote <memory-git-url> --raw-remote <raw-git-url>
   ```

   Creates `~/.tacit/config.yaml`, `~/.tacit/memory`, and `~/.tacit/raw`.

2. **Start the local service**

   ```bash
   tacit serve
   ```

   Opens the Web UI at `http://127.0.0.1:18888/` (also reachable from other devices on your LAN or private VPN such as Tailscale—no login password, restricted strictly to loopback and private-network peers).

3. **Configure models and clients in the Web UI**

   Open **Settings** (`/ui/settings`) to:
   - Configure your **Embedding** and **Decision** models (test connectivity before saving via the inline probe button);
   - Add one or more clients from built-in presets (Claude Code, Codex, OpenCode, Pi, Oh My Pi, Antigravity, DeepSeek Harness, Hermes) or custom paths;
   - Click **Restart** to apply changes. Managed context blocks are written immediately, and transcript capture begins automatically for configured session directories.

<details>
<summary>Common CLI commands & multi-machine sync</summary>

Agents can run `tacit guide` anytime for the full writing manual, or `tacit <command> --help` for flags:

```bash
tacit search "cache ttl jitter"              # Two-layer hybrid search (Pages + Transcripts)
tacit page new <slug> --type decision ...    # Create a curated page (1-step duplicate gate)
tacit ws show <name>                         # Read an active workstream handoff
tacit rules show <domain> --client claude    # Load on-demand domain rules
tacit raw list --limit 10                    # Inspect recently active captured transcripts
tacit raw scan --force && tacit sync         # Capture active sessions & sync before switching machines
tacit review list                            # Inspect staged rule candidates
tacit status                                 # Full service, sync, model & client health check
```

**Multi-machine Git sync**: Point `memory/` and `raw/` at two empty private Git remotes (`git init --bare` on your own server or empty private repos on a Git host). The service pulls every 5 minutes by default, auto-replays unpushed service writes on rebase conflicts (preserving old commits under `refs/tacit/replayed`), and pauses safely for manual resolution if hand-edited files conflict. See [`docs/operations.md`](docs/operations.md).

</details>

## How It Works

### Four Memory Layers

| Layer | Storage | What it holds | How it enters context |
| :--- | :--- | :--- | :--- |
| **Persona** | `memory/persona.md` & `candidates.md` | Rules (`Must`, `Defaults`, `About me`, `Capabilities`) and triggered `Domain` blocks, filterable by `{machine,client\|client}` tags | Filtered global rules and domain triggers stay resident in the managed block; domain details load via `tacit rules show` |
| **Workstreams** | `memory/workstreams/<slug>.md` | Ongoing efforts (`Background`, `Conventions`, `State`, rolling 10-line `Log`) with `active \| paused \| done` status | One-line summaries of `active` workstreams stay resident; full handoff loads via `tacit ws show` |
| **Pages** | `memory/pages/<slug>.md` | Flat Markdown knowledge pages (`decision`, `lesson`, `reference`) with `[[slug]]` links, `supersedes` evolution chains, and `## Sources` | Retrieved on demand via `tacit search`, prioritized ahead of raw transcripts |
| **Transcripts** | `raw/<machine>/<client>/<YYYY-MM>/<session>.jsonl` | Redacted primary conversation logs with native titles and single-line tool intents | Never injected; searched as the fallback layer returning line-range citations (`raw:<id>#L<from>-<to>`) |

### Architecture Flow

```mermaid
flowchart LR
    Session[Agent Session] <-->|Managed block| Context[Client Context File]
    Session -->|tacit search / write CLI| Service[TacitMemory Service]
    Service -->|Credential check +<br>1-step duplicate gate| Memory[(memory/<br>Markdown + Git)]
    Clients[Client Logs] -->|Background capture<br>+ redaction| Raw[(raw/<br>JSONL + Git)]
    Memory & Raw -->|Incremental sync| Index[(cache/index.db<br>SQLite FTS5 + SIMD)]
    Index -->|Top-8 + Top-8<br>+ 17-way decision| Service
    Service <-->|Private-network HTTP| Web[Paper-Desk Web UI]
```

## Auxiliary Models

TacitMemory uses **two lightweight HTTP models** (no reranker needed). The service can start with models blank so you can fill them in on the Web Settings page; once both are configured, retrieval and writes are enabled (temporary runtime outages degrade searches gracefully to full-text or unranked results without losing data).

| Model | Role | Supported Protocols |
| :--- | :--- | :--- |
| **Embedding** | Semantic vector retrieval across Pages and Transcripts, plus pre-gate neighbor recall | **OpenAI Embeddings** (works with OpenAI, Ollama, `llama.cpp`, vLLM, Cloudflare Workers AI, etc.) |
| **Decision** | Single-shot multiple-choice scoring for search ranking/abstention (`17-way`, default `abstainThreshold = 0.85`) and write duplicate checking (`6-way`, `0.50`) — returns option probabilities with no free-text generation | **System One** protocol (e.g., TypeSafe `jev-latest`); built-in `provider: cloudflare` adapter for Cloudflare Workers AI |

<details>
<summary>Reference model combinations</summary>

Any compatible local inference server or cloud API works. Two common setups:

- **Zero self-hosting (Cloudflare Workers AI)**:
  - Embedding: `@cf/baai/bge-m3` via Cloudflare's OpenAI-compatible embeddings endpoint (`https://api.cloudflare.com/client/v4/accounts/<ACCOUNT_ID>/ai/v1/embeddings`).
  - Decision: `@cf/cloudflare/clef` or `@cf/cloudflare/clef-flash` with `provider: cloudflare`.
- **Local embeddings + cloud decision**:
  - Embedding: Local `Qwen3-Embedding-0.6B` via `llama.cpp` / Ollama / vLLM (`/v1/embeddings`), keeping indexed text local.
  - Decision: Cloud TypeSafe `jev-latest` (default System One protocol).

API keys can be stored in `config.yaml` (never returned by the settings API) or supplied via `TACIT_EMBEDDING_API_KEY` and `TACIT_DECISION_API_KEY`. Default thresholds are calibrated against `jev-latest`; review `retrieval.abstainThreshold` in [`docs/configuration.md`](docs/configuration.md) when switching decision models.

</details>

## Security Boundary

TacitMemory is built for single-user local and trusted private-network use (LAN / Tailscale):

- Listens on `0.0.0.0:<port>` with no login password, allowing **only loopback and private-network source IPs** (`127/8`, `10/8`, `172.16/12`, `192.168/16`, `100.64/10`, `fc00::/7`, `fe80::/10`) based on the direct socket peer address (never `X-Forwarded-For` — do not expose behind a reverse proxy or public load balancer).
- Enforces same-origin `Origin`, `Host` DNS-rebinding checks (loopback, direct IP, machine hostname/`.local`/`.ts.net`, or `server.allowedHosts`), and `Content-Type: application/json` on mutations.
- Hard-blocks suspected secrets before writing to `memory/` and automatically redacts credentials in `raw/` transcripts.

## Screenshots

<details open>
<summary>Explore the Paper-Desk Web UI (Persona, Workstreams, Pages, Transcripts, Search, Appearance)</summary>

| Persona & Domain Rules | Workstreams & Handoff Log |
| :---: | :---: |
| ![Persona](docs/images/memory-persona.png) | ![Workstreams](docs/images/memory-workstreams.png) |

| Curated Pages & Evolution | Captured Transcript Reader |
| :---: | :---: |
| ![Pages](docs/images/memory-pages.png) | ![Transcripts](docs/images/memory-raw.png) |

| Dual-Layer Hybrid Search | Tactile Paper Appearance (WebGL2) |
| :---: | :---: |
| ![Search](docs/images/memory-search.png) | ![Appearance](docs/images/settings-appearance.png) |

</details>

## Benchmarks

The repository ships a reproducible benchmark tool (`benchmarks/TacitMemory.Benchmarks`) covering local index/search performance (`perf`) and full retrieval/abstention regression (`regress`) across three datasets.

### Local Index & Pipeline Performance (`perf`)

Apple Silicon macOS, Release build, `1024`-dim vectors (excluding external model inference):

| Chunks | Cold Sync | Incremental Sync | FTS5 P50 / P95 | Hybrid P50 / P95 | End-to-End P50 / P95 |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 500 | 139.1 ms | 6.8 ms | 0.24 / 0.36 ms | 1.32 / 1.55 ms | 5.12 / 6.57 ms |
| 2,000 | 471.5 ms | 30.1 ms | 0.48 / 1.21 ms | 4.91 / 6.36 ms | 22.88 / 29.35 ms |
| 10,000 | 2,493.9 ms | 135.5 ms | 1.89 / 6.05 ms | 22.64 / 26.94 ms | 133.98 / 202.47 ms |

### Retrieval & Abstention Baseline (`regress`, default `abstainThreshold = 0.85`)

Measured with local `qwen3-embedding-0.6b` + cloud `jev-latest` (average ~240 ms per uncached decision call):

| Dataset | Queries | Recall@5 | Hit@1 | All@5 | MRR | False Abstain | True Abstain |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: |
| Built-in corpus (`own`) | 92 (73 pos / 19 neg) | 99.3% | 100.0% | 98.6% | 1.000 | 0.0% | 89.5% |
| LongMemEval-S | 487 (458 pos / 29 neg) | 83.2% | 88.4% | 74.7% | 0.893 | 9.4% | 65.5% |
| LoCoMo | 1,982 (all pos, incl. 446 adversarial) | 86.1% | 81.5% | 81.6% | 0.852 | 6.6% | — |

See [`docs/benchmarks.md`](docs/benchmarks.md) for per-category breakdowns, threshold sweeps, and commands.

## Documentation

> Note: Detailed reference docs under `docs/` are written in Simplified Chinese; `tacit --help`, `tacit guide`, and `/api/openapi.json` are in English.

- [`docs/design.md`](docs/design.md) — Four-layer memory, 1-step gatekeeper, two-layer retrieval, Web UI, and security boundaries
- [`docs/decisions.md`](docs/decisions.md) — Current architectural decisions, rationale, and rejected alternatives
- [`docs/configuration.md`](docs/configuration.md) — `TACIT_HOME`, environment variables, `config.yaml` schema, and Web Settings scope
- [`docs/memory-files.md`](docs/memory-files.md) — `memory/` Markdown and `raw/` JSONL file formats
- [`docs/operations.md`](docs/operations.md) — Data layout, dual-repo Git sync, transcript capture, background services, troubleshooting, and packaging
- [`docs/development.md`](docs/development.md) — Codebase map, testing seams, adding new transcript formats, Web conventions, and glossary
- [`docs/benchmarks.md`](docs/benchmarks.md) — Performance and retrieval regression suite usage and baselines
- [`docs/migration-v2.md`](docs/migration-v2.md) — v1 → v2 manual migration guide and `tacit check` verification
- [`CHANGELOG.md`](CHANGELOG.md) — Bilingual release notes and version history

## License & Feedback

Released under the [Apache License 2.0](LICENSE). Third-party notices bundled in release archives are listed in `THIRD-PARTY-NOTICES.txt`. Questions, suggestions, and bug reports are welcome via [GitHub Issues](https://github.com/kearril/tacit-memory/issues).
