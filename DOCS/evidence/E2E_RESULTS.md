# End-to-end test results

Run: 2026-12-01T21:04:40+03:00 on this Windows host, real server + real model (no mocks). Mode: online.

| Step | Result | Time | Detail |
|---|---|---|---|
| 1. Start the server on the LAN (no Ollama involved) | PASS | 0.94 s | LAN urls ['http://192.168.68.115:47800', 'http://local-ai.local:47800'] |
| 2. Engine + Fast model installed and verified (downloaded by the app if missing) | PASS | 0.98 s | Qwen3.5-2B-Q4_K_M.gguf sha256 re-verified on disk |
| 3. Start the AI: our own llama-server child, loopback only | PASS | 2.78 s | pid 35204 child of server pid 29432, listens on 127.0.0.1 only, GPU NVIDIA GeForce RTX 4060 Laptop GPU, load 1865 ms |
| 4. Pair client A from the QR link over the LAN address | PASS | 0.13 s | QR -> http://192.168.68.115:47800/pair#code=... ; device dev_f080d7d3c761daed |
| 5. Ask a question over the LAN: real token stream + host's real date | PASS | 1.27 s | date answer '2026-12-01' ; 74 tokens, first token 78 ms, 122.4 tok/s |
| 6. Streaming really streams (many token events, first before last) | PASS | 0.97 s | 109 token events spread over 0.86s |
| 7. OpenAI-compatible endpoint (non-stream + stream) | PASS | 0.33 s | non-stream 'Okay.', 12 stream chunks, models ['fast'] |
| 8. Two devices at once: queue + isolation | PASS | 0.69 s | both answered; queued: ['B']; B cannot read A's conversations (404) |
| 9. A client in WSL (separate VM, own network stack) | PASS | 6.66 s | WSL 192.168.15.241 -> 192.168.68.115: paired (server saw 192.168.68.115) and answered 'Jupiter' |
| 10. Engine crash -> automatic restart | PASS | 5.69 s | killed pid 35204; back as pid 520 in 4.3s, restarts=1 |
| 11. Restart the whole server; device reconnects with its saved token | PASS | 3.07 s | after restart /api/me = E2E client A; chat ok (model auto-started) |
| 12. Revoke client A: A rejected, B unaffected | PASS | 0.05 s | A -> 401 DEVICE_REVOKED; B still works (E2E client B) |
| 13. Unauthenticated access and the raw engine port | PASS | 2.04 s | no-token -> 401; admin from LAN -> 403; engine port 64715 closed on 192.168.68.115, 401 without key on loopback |
| 14. mDNS discovery of _localai._tcp.local | PASS | 3.09 s | Local AI Server._localai._tcp.local @ ['192.168.68.115']:47800 |
| 15. Connection audit during inference (offline capability) | PASS | 2.52 s | peers seen: ['127.0.0.1', '192.168.68.115', '::'] (all loopback/private: no internet needed) |
| 16. Metrics recorded | PASS | 0.04 s | {"requests": 73, "errors": 1, "cancelled": 4, "completionTokens": 3181, "avgFirstTokenMs": 414.1, "avgTotalMs": 786.3, "avgTokensPerSecond": 108.7, "p95TotalMs": 2065} |

## Facts

```json
{
  "mode": "online",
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
    "loadMs": 1865,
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
    "firstTokenMs": 78,
    "totalMs": 674,
    "tokensPerSecond": 122.4
  },
  "answer": "A local AI server is a private computing device running on your own hardware that hosts the artificial intelligence models and inference engines for machine learning tasks. This architecture runs entirely on the user's local network without requiring the data or model weights to be transmitted over the internet. Consequently, it ensures that your personal data remains encrypted and never leaves your local environment for processing or storage.",
  "streaming": {
    "tokenEvents": 109,
    "firstEventS": 0.08,
    "lastEventS": 0.942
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
    "requests": 73,
    "errors": 1,
    "cancelled": 4,
    "completionTokens": 3181,
    "avgFirstTokenMs": 414.1,
    "avgTotalMs": 786.3,
    "avgTokensPerSecond": 108.7,
    "p95TotalMs": 2065
  }
}
```
