# Testing

| Suite | Count | Runs | Command |
|---|---|---|---|
| Backend unit tests | 81 | no GPU, no network | `dotnet test BACKEND/tests/UnitTests` |
| Backend integration tests | 33 | real HTTP pipeline + real SQLite, scripted runtime | `dotnet test BACKEND/tests/IntegrationTests` |
| Dashboard unit tests | 6 | Node | `cd DASHBOARD ; npm test` |
| Dashboard live QA | — | Playwright against the real server (desktop + 390×844 phone viewport) | see `DASHBOARD/README.md` |
| **Real end-to-end** | 16 steps | real server on the LAN, real llama.cpp, real model, WSL VM client | `python tests/e2e/e2e_test.py` |
| **Offline simulation** | 17 steps | as above with the server's internet cut | `python tests/e2e/e2e_test.py --offline-sim` |

All suites pass at the time of writing: **114/114** .NET tests, 6/6 front-end tests, **16/16** E2E, **17/17** offline E2E
(`DOCS/evidence/`).

## Unit tests (`BACKEND/tests/UnitTests`)

| Area | What is proven |
|---|---|
| Pairing | full flow issues a token and stores only its hash; pending until approval; token delivered once; QR single-use; expiry; forged secret; 5 wrong manual codes burn the session; new session invalidates the old QR; shared QR between Hub and dashboard; wrong poll secret; denial; approval window; auto-approve |
| Tokens / devices | malformed and unknown tokens rejected + audited; revoking A leaves B working; rename; name sanitising; token format and entropy |
| Queue | FIFO with concurrency 1; full line; per-device limit; leaving promotes; raising concurrency starts waiters; cancellation while waiting |
| Context | everything fits; oldest dropped first; newest always kept; no leading assistant turn; titles |
| Date context | real date/time/zone from the clock (incl. date rollover in Asia/Baghdad); computed per request; no machine identifiers |
| Recommendation | low-end → Fast; 16 GB no GPU → Balanced; 8 GB GPU → Best; integrated GPUs ignored; tiny machine unsupported; no-AVX2 only possible; adapter-name classification |
| Catalog / settings | shipped catalog valid; invalid sha / http / path traversal / non-gguf / RAM rejected; settings validation |
| Downloads / model files | success with progress; checksum mismatch deletes; resume with Range; server ignoring Range; oversize refused; corrupt detection (flipped byte, truncation, missing marker) |
| llama.cpp runtime | `--list-devices` parsing; discrete GPU chosen, integrated never, too-small GPU → CPU; **engine bound to 127.0.0.1 with an API key, no web UI**; context × slots; SSE chunk parsing incl. usage and timings |
| mDNS | DNS message round-trip; malformed packets ignored (empty, short, pointer loop, absurd counts); browse query answered with PTR/SRV/TXT/A (legacy unicast rules); host-name query; unrelated queries ignored |
| Logging | tokens, admin keys, bearer headers and pairing secrets are redacted |

## Integration tests (`BACKEND/tests/IntegrationTests`)

The real composition root (`LocalAiServerApp.Build`) runs on ASP.NET Core's TestServer with a temp data folder and real SQLite. Only the
inference runtime is replaced by `ScriptedRuntime` (deterministic tokens, delays, crash simulation), and model downloads hit an in-memory
HTTP handler serving a small file whose SHA-256 is pinned in a test catalog. A startup filter sets the client IP from a test header, so
LAN vs host requests are simulated.

| Area | Tests |
|---|---|
| Security | public endpoints reveal nothing secret; pairing over HTTP; unauthenticated / forged / malformed tokens → 401 on `/api/*` and `/v1/*`; chat never reaches the runtime without auth; revoked device → `DEVICE_REVOKED` while another works; **admin API host-only** (LAN IP with key, no key, wrong key, foreign Host header, device token → 403); pairing rate limit (10 then 429); malformed JSON 400, too-long message 400, 2 MB body 413; **no token in the database, WAL or logs**; devices and conversations survive a restart |
| Chat | SSE event order and content; conversation persisted; usage recorded; **one leading system message with today's date**; history sent when continuing; clear; **cross-device isolation** (read, delete, continue, list, cancel → 404); **cancel mid-stream** keeps a partial answer and records `cancelled`; **concurrent devices queue** with position; per-device limit; host test chat |
| OpenAI API | models list shape; non-stream completion; system messages merged into one; last message must be user; text parts; stream chunk format + usage + `[DONE]`; unknown model 404; tool role 400; invalid temperature 400; API switched off → 404 |
| Models / runtime | install needs confirmation; NO_MODEL before; download → verify → auto-select → auto-start → chat works; corruption → verify false → start refused → repair → verified; remove unloads and deletes; selecting an uninstalled model refused |
| Supervision / settings | **crashed engine restarted automatically** (audit: crashed + restarted); stopped AI → `MODEL_NOT_LOADED`, start brings it back; invalid settings 400; valid settings change queue concurrency and server name; QR points to `/pair#code=` |

## Real end-to-end test (`tests/e2e/e2e_test.py`)

No mocks. It launches `artifacts/server` on the LAN and performs, through the LAN address: install/verify of the engine and Fast model;
start AI and prove the engine is **our child process listening on 127.0.0.1 only** (not Ollama); pair client A from the QR link; real
streamed answers incl. the **real date**; streaming proof (109 token events); OpenAI endpoint stream + non-stream; two devices
concurrently (queue + isolation); a **client inside WSL** (separate VM) pairing and chatting; **killing the engine** and automatic recovery;
**restarting the whole server** and reconnecting with the saved token; **revocation**; unauthenticated access and the **raw engine port
closed on the LAN**; **mDNS discovery**; a **connection audit** during inference (no internet peers); usage metrics.

Results: [`DOCS/evidence/E2E_RESULTS.md`](evidence/E2E_RESULTS.md) (16/16) and
[`E2E_RESULTS_OFFLINE_SIM.md`](evidence/E2E_RESULTS_OFFLINE_SIM.md) (17/17).

## Still requiring a person

- A **physical phone** on the Wi-Fi scanning the QR (the phone UI was verified in a 390×844 browser viewport; network access from another
  machine was verified with the WSL VM). Needs the firewall rule from `install.ps1` on this Public-profile Wi-Fi.
- **Unplugging the internet** physically (simulated as above).
- Hardware without a GPU / with AMD or Intel Arc GPUs, and 8 GB machines.
