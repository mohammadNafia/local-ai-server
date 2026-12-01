# Model management

Decision record: [ADR-006](ADR/ADR-006-model-management.md).

## The catalog — single source of truth

`BACKEND/catalog/models.json` (copied next to the server as `catalog/models.json`). No URL or checksum appears anywhere else in the code.

```json
{
  "id": "fast",
  "tier": "fast",
  "displayName": "Fast",
  "description": "Quick answers on almost any computer…",
  "fileName": "Qwen3.5-2B-Q4_K_M.gguf",
  "downloadUrl": "https://huggingface.co/unsloth/Qwen3.5-2B-GGUF/resolve/<commit>/Qwen3.5-2B-Q4_K_M.gguf",
  "sha256": "aaf42c8b…",
  "sizeBytes": 1280835840,
  "minRamGb": 4,
  "recommendedRamGb": 8,
  "contextLength": 32768,
  "family": "Qwen3.5", "parameters": "2B", "quantization": "Q4_K_M", "license": "Apache-2.0"
}
```

The same file pins the engine (`engines[]`: id, version, platform, URL, SHA-256, size, executable). Validation at start: https only,
64-hex SHA-256, bare `.gguf` file name, `recommendedRam ≥ minRam > 0`, context 512–262144, unique ids. To add a model: append an entry
with its pinned URL, size and SHA-256 (e.g. from the Hugging Face file page's LFS info) and restart.

## User-facing choices

The dashboard's **AI** page shows three cards — **Fast**, **Balanced**, **Best Quality** — each with a plain description, the download size,
and the verdict for *this* computer from `ModelRecommender` ("Recommended for this computer", "Will run, slowly", "Too large"). File names,
quantization, context length, SHA-256 and URLs are only under **Advanced**.

## Operations

| Action | API | Behaviour |
|---|---|---|
| List | `GET /api/admin/models` | catalog + state (`notInstalled`, `partial`, `installed`, `corrupt`) + active/loaded + job progress + recommendation + free disk |
| Download | `POST /api/admin/models/{id}/install {confirm:true}` | `409 CONFIRMATION_REQUIRED` without confirm; disk check; engine installed first if needed; background job |
| Progress | (poll the list) | `doneBytes`, `totalBytes`, `bytesPerSecond` (2-second window), `status` downloading → verifying → completed |
| Cancel | `POST /api/admin/models/{id}/cancel` | stops writing; deletes the partial file after the task ends |
| Verify | `POST /api/admin/models/{id}/verify` | re-hashes the file; mismatch → `corrupt` (and unloads it if it was loaded) |
| Repair | `POST /api/admin/models/{id}/repair {confirm:true}` | delete + download again |
| Remove | `DELETE /api/admin/models/{id}` | cancel job, unload if loaded, delete files, pick another active model if any |
| Select | `POST /api/admin/models/{id}/select {start:true}` | must be installed; becomes active; loaded (previous one unloaded) |
| Start / stop | `POST /api/admin/runtime/start` · `/stop` | load / unload the active model |

## Integrity

- Download into `<file>.partial` while hashing; resume after interruption with an HTTP Range request (the existing bytes are re-hashed
  first); if the server ignores Range the download restarts cleanly; more bytes than pinned → refused.
- Accepted only if size **and** SHA-256 match; otherwise the file is deleted (`CHECKSUM_MISMATCH`: "Model verification failed: the file is
  damaged. Repair the download?").
- `installed` means: file present, exact size, and `<file>.verified` contains the pinned SHA-256. A file without the marker (e.g. copied in
  by hand, or a crash mid-rename) or with the wrong size is `corrupt` and is never loaded (`MODEL_CORRUPT`).
- Install metadata (model id, file, SHA-256, size, installed/verified time) is recorded in the `model_installs` table; the model itself is
  never stored in the database.

## Storage

`%LOCALAPPDATA%\LocalAIServer\models\` — one folder; the dashboard shows its path and the free disk space. Downloads need the model size +
512 MB free.

## Tests

Unit: verified download success / checksum mismatch / resume with Range / server ignoring Range / oversize; model store corrupt detection
(flipped byte, truncated file, missing marker); catalog validation. Integration: install requires confirmation → download → verify →
auto-select → auto-start; corruption → verify fails → start refused → repair → verified; remove; selecting an uninstalled model refused.
E2E: real 1.28 GB download (first run), SHA-256 re-verification of the real file, offline download failure.
