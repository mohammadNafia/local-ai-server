# End-to-end test results (offline simulation)

Run: 2026-12-01T20:55:12+03:00 on this Windows host, real server + real model (no mocks). Mode: offline-simulation (server has no internet).

| Step | Result | Time | Detail |
|---|---|---|---|
| 1. Start the server on the LAN (no Ollama involved) | PASS | 0.97 s | LAN urls ['http://192.168.68.115:47800', 'http://local-ai.local:47800'] |
| 1b. Internet really unavailable to the server (offline simulation only) | PASS | 3.11 s | download of 'balanced' failed with DOWNLOAD_FAILED as expected: 'The download failed. Check the internet connection and try again.' |
| 2. Engine + Fast model installed and verified (downloaded by the app if missing) | PASS | 1.02 s | Qwen3.5-2B-Q4_K_M.gguf sha256 re-verified on disk |
| 3. Start the AI: our own llama-server child, loopback only | PASS | 2.01 s | pid 19136 child of server pid 31448, listens on 127.0.0.1 only, GPU NVIDIA GeForce RTX 4060 Laptop GPU, load 1895 ms |
| 4. Pair client A from the QR link over the LAN address | PASS | 0.17 s | QR -> http://192.168.68.115:47800/pair#code=... ; device dev_0ee2e4415231c2fa |
| 5. Ask a question over the LAN: real token stream + host's real date | PASS | 1.36 s | date answer '2026-12-01' ; 74 tokens, first token 85 ms, 130 tok/s |
| 6. Streaming really streams (many token events, first before last) | PASS | 0.92 s | 109 token events spread over 0.82s |
| 7. OpenAI-compatible endpoint (non-stream + stream) | PASS | 0.38 s | non-stream 'OK.', 19 stream chunks, models ['fast'] |
| 8. Two devices at once: queue + isolation | PASS | 0.51 s | both answered; queued: ['B']; B cannot read A's conversations (404) |
| 9. A client in WSL (separate VM, own network stack) | PASS | 7.0 s | WSL 192.168.15.241 -> 192.168.68.115: paired (server saw 192.168.68.115) and answered 'Jupiter' |
| 10. Engine crash -> automatic restart | PASS | 5.2 s | killed pid 19136; back as pid 16908 in 3.8s, restarts=1 |
| 11. Restart the whole server; device reconnects with its saved token | PASS | 2.93 s | after restart /api/me = E2E client A; chat ok (model auto-started) |
| 12. Revoke client A: A rejected, B unaffected | PASS | 0.03 s | A -> 401 DEVICE_REVOKED; B still works (E2E client B) |
| 13. Unauthenticated access and the raw engine port | PASS | 2.04 s | no-token -> 401; admin from LAN -> 403; engine port 63586 closed on 192.168.68.115, 401 without key on loopback |
| 14. mDNS discovery of _localai._tcp.local | PASS | 3.09 s | Local AI Server._localai._tcp.local @ ['192.168.68.115']:47800 |
| 15. Connection audit during inference (offline capability) | PASS | 2.59 s | peers seen: ['127.0.0.1', '192.168.68.115', '::'] (all loopback/private: no internet needed) |
| 16. Metrics recorded | PASS | 0.05 s | {"requests": 51, "errors": 1, "cancelled": 4, "completionTokens": 2357, "avgFirstTokenMs": 457.3, "avgTotalMs": 848.7, "avgTokensPerSecond": 116.1, "p95TotalMs": 3386} |

## Facts

```json
{
  "mode": "offline-simulation (server has no internet)",
  "urls": [
    "http://192.168.68.115:47800",
    "http://local-ai.local:47800"
  ],
  "hardware": {
    "cpuName": "13th Gen Intel(R) Core(TM) i7-13650HX",
    "logicalCores": 20,
    "totalRamBytes": 16777961472,
    "avx2": true
  },
  "gpus": [
    "NVIDIA GeForce RTX 4060 Laptop GPU",
    "Intel(R) UHD Graphics"
  ],
  "model": {
    "id": "fast",
    "fileName": "Qwen3.5-2B-Q4_K_M.gguf",
    "sizeBytes": 1280835840,
    "sha256": "aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223",
    "parameters": "2B",
    "quantization": "Q4_K_M"
  },
  "runtime": {
    "engine": "llama.cpp b12870",
    "accelerator": "GPU",
    "device": "NVIDIA GeForce RTX 4060 Laptop GPU",
    "loadMs": 1895,
    "engineExe": "C:\\Users\\Administrator\\AppData\\Local\\LocalAIServer\\engine\\llama.cpp-b12870-vulkan-win-x64\\llama-server.exe",
    "listens": "127.0.0.1"
  },
  "ollamaRunningOnMachine": true,
  "dateAnswer": "2026-12-01",
  "chatMetrics": {
    "promptTokens": 143,
    "completionTokens": 74,
    "queuedMs": 0,
    "loadMs": null,
    "firstTokenMs": 85,
    "totalMs": 646,
    "tokensPerSecond": 130
  },
  "answer": "A local AI server is a specialized computer device or software running directly on your own network that processes data and executes tasks independently. It eliminates the need to send your data to the internet by handling requests locally, which significantly reduces latency and internet usage. You can control what information is processed and how it is utilized, giving you full privacy and autonomy over your data handling.",
  "streaming": {
    "tokenEvents": 109,
    "firstEventS": 0.068,
    "lastEventS": 0.886
  },
  "wsl": {
    "wslIp": "192.168.15.241",
    "serverSawAddress": "192.168.68.115",
    "answer": "Jupiter"
  },
  "mdns": [
    {
      "instance": "Local AI Server._localai._tcp.local",
      "host": "local-ai.local",
      "port": 47800,
      "addresses": [
        "192.168.68.115"
      ],
      "txt": {
        "v": "1.0.0",
        "api": "/api",
        "openai": "/v1",
        "pair": "required"
      }
    }
  ],
  "remotePeersDuringInference": [
    "127.0.0.1",
    "192.168.68.115",
    "::"
  ],
  "usage": {
    "requests": 51,
    "errors": 1,
    "cancelled": 4,
    "completionTokens": 2357,
    "avgFirstTokenMs": 457.3,
    "avgTotalMs": 848.7,
    "avgTokensPerSecond": 116.1,
    "p95TotalMs": 3386
  }
}
```
