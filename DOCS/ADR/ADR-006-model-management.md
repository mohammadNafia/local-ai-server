# ADR-006: Model management

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

Models are gigabytes. Downloads must never be silent, must survive dropped connections, and a damaged or tampered file must never be
loaded. URLs and checksums must not be scattered through the code.

## Decision

- **One catalog file** `BACKEND/catalog/models.json` (copied next to the app) lists the engine build and three models — **Fast**
  (Qwen3.5 2B Q4_K_M, 1.28 GB), **Balanced** (Qwen3.5 4B, 2.74 GB), **Best Quality** (Qwen3.5 9B, 5.68 GB) — each with an https URL pinned
  to a repository commit, exact byte size, SHA-256, minimum/recommended RAM and context length. Entries are validated at start (https only,
  64-hex SHA-256, bare `.gguf` file name — no path traversal, sane RAM values, unique ids); an invalid catalog stops the server.
- **Explicit confirmation:** `POST /api/admin/models/{id}/install` returns `409 CONFIRMATION_REQUIRED` unless `{"confirm": true}`; the
  dashboard shows the size and free disk space first.
- **Verified download** (`VerifiedDownloader`): stream into `file.partial` while hashing; resume with HTTP Range; restart cleanly if the
  server ignores Range; refuse more bytes than pinned; accept only the exact size + SHA-256; delete on mismatch; check free disk
  (size + 512 MB).
- **Installed = exact size + `.verified` marker** holding the SHA-256. A file without the marker or with the wrong size is reported
  **corrupt**; *Verify* re-hashes on demand; *Repair* deletes and re-downloads (confirmation required).
- One folder: `%LOCALAPPDATA%\LocalAIServer\models`. Model files are never stored in the database (only metadata in `model_installs`).
- *Cancel* stops writing and removes the partial file after the download task has ended; *Remove* unloads the model first.
- The first installed model becomes the active one and is started automatically. The hardware recommender (`ModelRecommender`) labels each
  model Good / Possible / Too large for this computer and recommends one; the user sees Fast / Balanced / Best Quality, with technical
  details only under *Advanced*.

## Alternatives rejected

- *Hugging Face "latest" URLs* — content can change under the same name; pinning to a commit + SHA-256 makes downloads reproducible.
- *Trusting TLS alone* — protects the transport, not a wrong or replaced file.
- *Ollama's model registry* — requires Ollama.

## Licences

llama.cpp: MIT. Qwen3.5 models: Apache-2.0 (GGUF quantizations by unsloth).
