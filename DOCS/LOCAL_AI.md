# Local AI: the embedded engine

Decision record: [ADR-001](ADR/ADR-001-embedded-local-inference-runtime.md). Ollama is **not required** and never contacted.

## What runs

| Item | Value |
|---|---|
| Engine | llama.cpp `llama-server`, release **b12870**, Vulkan build for Windows x64 (MIT) |
| Engine download | 39,466,617 bytes, SHA-256 `7f24623b…201ed0` (pinned in `BACKEND/catalog/models.json`) |
| Models | Qwen3.5 2B / 4B / 9B, GGUF `Q4_K_M` (Apache-2.0), pinned by commit + SHA-256 |
| Where | `%LOCALAPPDATA%\LocalAIServer\engine\…` and `…\models\` |
| Process | child of the server, inside a kill-on-close job object |
| Binding | `127.0.0.1`, random free port, random per-run `--api-key`, `--no-webui` |

Command line used for each load (from `LlamaCppRuntime.Arguments`):

```
llama-server.exe -m <models>\Qwen3.5-2B-Q4_K_M.gguf --alias fast --host 127.0.0.1 --port <random> --api-key <random>
                 -c <context × slots> --parallel <slots> --no-webui --jinja --reasoning off
                 --device Vulkan1 -ngl 999      (GPU)   |   --device none -ngl 0   (CPU)
```

## Lifecycle (`RuntimeCoordinator` + `LlamaCppRuntime`)

1. **Engine install** — once, when the first model is installed or the AI is started: pinned zip (or a bundled offline copy with the same
   hash) → SHA-256 check → extract to a staging folder → move into place → record the hash of `llama-server.exe`.
2. **Load** — `--list-devices` → pick the discrete GPU with the most free memory if the whole model fits (`size × 1.2 + 512 MB`), otherwise
   the CPU; refuse with `LOW_MEMORY` when free RAM is below `size × 1.15 + 384 MB` (CPU) or 768 MB (GPU); start; poll `/health` (≤ 3 min);
   one 1-token warm-up request (GPU shader compilation happens here, not on the first user's question).
3. **Serve** — streaming `/v1/chat/completions` calls on loopback with the per-run key; `stream_options.include_usage` and llama.cpp's
   `timings` give token counts and tokens/s.
4. **Crash** — an unexpected exit sets `ENGINE_CRASHED`, logs the engine's last 200 lines to `logs\engine.log` (key redacted) and raises
   `Crashed`. The coordinator restarts it after 2 s (max 3 times in 10 minutes). A request arriving meanwhile loads it on demand.
5. **Self-repair** — if the engine fails to start and `llama-server.exe` no longer matches the recorded hash (antivirus quarantine, disk
   damage), the marker is removed so the next start re-downloads and re-verifies the engine.
6. **Stop / unload** — *Stop AI*, removing the active model, or quitting the app kills the process (and the job object guarantees it if the
   app itself crashes).

## Hardware detection and recommendation

`HardwareInfoProvider` reads: OS and architecture, CPU name (registry), logical cores, AVX/AVX2/AVX-512 (`System.Runtime.Intrinsics`),
total/free RAM (`GlobalMemoryStatusEx`), free disk, GPUs from `nvidia-smi` (exact VRAM) and the Windows display-adapter registry class
(name + 64-bit `qwMemorySize`, covers AMD and Intel). Integrated adapters (Intel UHD/Iris, AMD "Radeon(TM) Graphics", basic/virtual
display) are marked and never used.

`ModelRecommender` (Domain, pure, unit-tested) classifies each model:

| Result | Rule |
|---|---|
| **Good** | fits on the discrete GPU's memory, or total RAM ≥ the model's recommended RAM and the CPU has AVX2 |
| **Possible** | fits in RAM but below the recommendation, or the CPU lacks AVX2 |
| **Too large** | total RAM below the model's minimum, or below the CPU working set + 1 GB |

The recommended model is the largest *Good* one (or the smallest *Possible*); the machine is classed Low / Medium / High / Unsupported.
The development laptop (i7-13650HX, 16 GB, RTX 4060 Laptop 8 GB) is **High**: all three models run fully on the GPU.

| Choice | Model | Download | Min / recommended RAM |
|---|---|---|---|
| Fast | Qwen3.5 2B Q4_K_M | 1.28 GB | 4 / 8 GB |
| Balanced | Qwen3.5 4B Q4_K_M | 2.74 GB | 8 / 16 GB |
| Best Quality | Qwen3.5 9B Q4_K_M | 5.68 GB | 12 / 24 GB (or an 8 GB GPU) |

## Prompt construction and the current date

Every request — native chat, the host's test chat and the OpenAI-compatible API — is sent with **one leading system message**:

```
<host's system prompt (Settings)>

Runtime context (authoritative; never guess the date or time from training data):
- Current date: 2026-12-01 (Tuesday)
- Current local time: 20:35
- Timezone: Asia/Baghdad (UTC+03:00)
- Host: Local AI Server, a private AI server on the user's local network (Windows)
```

- Values come from `IClock` **at the moment of each request**: never cached, never pinned, no stored "today" setting. `SystemClock`
  re-reads the Windows time zone on every call, so a time-zone change applies to the next question.
- Only the configured server *display name*, the platform family and the time zone are shared — not the Windows user name, machine name,
  IP addresses or hardware identifiers (unit test `Context_never_leaks_machine_identifiers`).
- Client `system` messages (OpenAI API) are merged into this one message; Qwen-style chat templates reject a second system message.
- Verified end to end: the model answered "2026-12-01" when asked the date (`DOCS/evidence/E2E_RESULTS.md`, step 5).

## Context management

Conversations keep their full history in SQLite; what is *sent* is trimmed by `ContextWindow.Fit` (Domain):

- budget = context tokens (default 8192) − reply tokens (default 1024) − system message;
- the newest user message is always kept (it is limited to 8,000 characters);
- older messages are dropped oldest-first, whole messages only; the history never starts with an assistant turn;
- tokens are estimated at 3 characters per token (safe for English, closer for code/Arabic) + 6 per message.

## Measured performance

Development laptop, Fast model on the GPU (ranges over the two recorded runs in `DOCS/evidence/`):

| Metric | Value |
|---|---|
| Engine install (download + verify + extract) | ~39 MB, once |
| Model load (cold process start + warm-up) | 1.9 s |
| First token (warm) | 78 – 85 ms |
| Generation speed | 122 – 130 tokens/s |
| Crash → back to ready | 3.8 – 4.3 s (2 s deliberate delay included) |
| Engine process memory (Fast, GPU) | ~1.5 GB working set |

CPU-only machines are expected to be far slower (the reference project measured roughly 20× lower prompt throughput on CPU for a similar
model); the Fast model is recommended there.
