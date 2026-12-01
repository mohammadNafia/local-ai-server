# ADR-001: Embedded local inference runtime (llama.cpp), no Ollama

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

The host user must not have to install or understand an inference server (Ollama, the llama.cpp CLI, ports). The application has to
obtain, start, supervise and stop the engine itself, on ordinary Windows laptops with or without a graphics card. Other devices must never
talk to the engine directly.

## Decision

1. **Seam.** The Application layer defines `ILocalInferenceRuntime` (`EnsureEngineAsync`, `LoadAsync`, `UnloadAsync`, `StreamChatAsync`,
   `Status`, `Crashed`). Nothing else in the server knows which engine runs.
2. **Default implementation `LlamaCppRuntime`.** It runs the official llama.cpp `llama-server` as a child process:
   - pinned build `b12870`, **Vulkan** variant for Windows x64 (MIT licence). The Vulkan build contains the same CPU kernels as the CPU
     build, so one binary serves NVIDIA, AMD and Intel Arc GPUs *and* CPU-only machines;
   - URL, size and SHA-256 come from the model catalog (ADR-006). The zip is verified, extracted to a staging folder and moved into
     place; the hash of the extracted `llama-server.exe` is recorded, so a damaged engine is detected and re-downloaded (self-repair);
   - an offline copy of the zip next to the application (`engine\<zip>`) is used when its hash matches (classroom installs without
     internet; `scripts/build.ps1 -BundleEngine`).
3. **Isolation.** `--host 127.0.0.1`, a random free port and a new random `--api-key` for every start, `--no-webui`. The engine cannot be
   reached from the LAN, and other local programs cannot use it without the per-run key.
4. **Placement.** Before each load the engine's own `--list-devices` output is parsed. The discrete GPU with the most free memory is used
   when the whole model fits (`model × 1.2 + 512 MB`); otherwise the CPU. Integrated graphics are never chosen (usually slower than the
   CPU, and they share system RAM).
5. **Safety.** A model is not loaded when free RAM cannot hold it (`LOW_MEMORY`) instead of freezing the computer.
6. **Lifetime.** The process is placed in a Windows job object with `KILL_ON_JOB_CLOSE`: if the server dies, the engine dies with it. An
   unexpected exit raises `Crashed`; `RuntimeCoordinator` restarts it (max 3 times in 10 minutes).
7. **Warm-up.** After loading, one 1-token generation runs so one-time GPU shader compilation is not paid by the first user.

## Alternatives rejected

| Option | Why not |
|---|---|
| Require Ollama | Explicitly forbidden by the requirements; a second install and service the user must understand. |
| Bundle Ollama | Its Windows distribution is ~1.7 GB (bundled CUDA) versus ~39 MB for the llama.cpp Vulkan zip; less control over binding and lifecycle. |
| llama.cpp CPU-only build | Same size class but much slower on machines with a GPU; the Vulkan build already includes the CPU path. |
| LLamaSharp (in-process bindings) | A native crash would take the whole server down; process isolation gives crash recovery for free. |
| ONNX Runtime GenAI / DirectML | Smaller model ecosystem than GGUF; would still need the same management code. A possible future `ILocalInferenceRuntime`. |
| llama-server "router mode" (download/load via its API) | Newer and fast-moving; we need our own integrity (SHA-256), confirmation and cancellation guarantees. |

## Consequences

- One ~39 MB engine download (once) plus the chosen model; no other prerequisites.
- Windows x64 only for the built-in engine (the catalog has one engine entry). Other platforms need another catalog entry or runtime.
- Measured on the development laptop (RTX 4060 Laptop GPU, 8 GB): the Fast model loads in ~1.9 s and generates 122–130 tokens/s
  (see `DOCS/evidence/E2E_RESULTS.md`).
