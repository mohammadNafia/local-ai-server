# End-to-end test results

Run: 2026-12-01T20:41:42+03:00 on this Windows host, real server + real model (no mocks).

| Step | Result | Time | Detail |
|---|---|---|---|
| 1. Start the server on the LAN (no Ollama involved) | PASS | 0.98 s | LAN urls ['http://192.168.68.115:47800', 'http://local-ai.local:47800'] |
| 2. Engine + Fast model installed and verified (downloaded by the app if missing) | PASS | 1.08 s | Qwen3.5-2B-Q4_K_M.gguf sha256 re-verified on disk |
| 3. Start the AI: our own llama-server child, loopback only | PASS | 3.22 s | pid 35356 child of server pid 33560, listens on 127.0.0.1 only, GPU NVIDIA GeForce RTX 4060 Laptop GPU, load 2157 ms |
| 4. Pair client A from the QR link over the LAN address | PASS | 0.13 s | QR -> http://192.168.68.115:47800/pair#code=... ; device dev_1b94411f158a8a04 |
| 5. Ask a question over the LAN: real token stream + host's real date | PASS | 1.01 s | date answer '2026-12-01' ; 72 tokens, first token 52 ms, 137.7 tok/s |
| 6. Streaming really streams (many token events, first before last) | PASS | 0.85 s | 109 token events spread over 0.78s |
| 7. OpenAI-compatible endpoint (non-stream + stream) | PASS | 0.22 s | non-stream 'OK', 12 stream chunks, models ['fast'] |
| 8. Two devices at once: queue + isolation | PASS | 0.47 s | both answered; queued: ['B']; B cannot read A's conversations (404) |
| 9. A client in WSL (separate VM, own network stack) | PASS | 5.42 s | WSL 192.168.15.241 -> 192.168.68.115: paired (server saw 192.168.68.115) and answered 'Saturn' |
| 10. Engine crash -> automatic restart | PASS | 5.16 s | killed pid 35356; back as pid 14556 in 3.8s, restarts=1 |
| 11. Restart the whole server; device reconnects with its saved token | PASS | 2.94 s | after restart /api/me = E2E client A; chat ok (model auto-started) |
| 12. Revoke client A: A rejected, B unaffected | PASS | 0.08 s | A -> 401 DEVICE_REVOKED; B still works (E2E client B) |
| 13. Unauthenticated access and the raw engine port | PASS | 2.05 s | no-token -> 401; admin from LAN -> 403; engine port 61622 closed on 192.168.68.115, 401 without key on loopback |
| 14. mDNS discovery of _localai._tcp.local | PASS | 3.12 s | Local AI Server._localai._tcp.local @ ['192.168.68.115']:47800 |
| 15. Connection audit during inference (offline capability) | PASS | 3.75 s | peers seen: ['127.0.0.1', '192.168.68.115', '::'] (all loopback/private: no internet needed) |
| 16. Metrics recorded | PASS | 0.04 s | {"requests": 39, "errors": 0, "cancelled": 4, "completionTokens": 1911, "avgFirstTokenMs": 499.5, "avgTotalMs": 908.7, "avgTokensPerSecond": 119.2, "p95TotalMs": 4196} |

## Facts

```json
{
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
    "loadMs": 2157,
    "engineExe": "C:\\Users\\Administrator\\AppData\\Local\\LocalAIServer\\engine\\llama.cpp-b12870-vulkan-win-x64\\llama-server.exe",
    "listens": "127.0.0.1"
  },
  "ollamaRunningOnMachine": true,
  "dateAnswer": "2026-12-01",
  "chatMetrics": {
    "promptTokens": 143,
    "completionTokens": 72,
    "queuedMs": 0,
    "loadMs": null,
    "firstTokenMs": 52,
    "totalMs": 568,
    "tokensPerSecond": 137.7
  },
  "answer": "A local AI server is a private computer device that runs artificial intelligence models independently of the cloud, allowing you to keep your data secure on your own hardware. It operates in real-time using your CPU and GPU to generate responses instantly without any internet connection. This setup provides complete control over privacy and reduces latency, making it ideal for sensitive applications or offline work.",
  "streaming": {
    "tokenEvents": 109,
    "firstEventS": 0.052,
    "lastEventS": 0.827
  },
  "wsl": {
    "wslIp": "192.168.15.241",
    "serverSawAddress": "192.168.68.115",
    "answer": "Saturn"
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
    "requests": 39,
    "errors": 0,
    "cancelled": 4,
    "completionTokens": 1911,
    "avgFirstTokenMs": 499.5,
    "avgTotalMs": 908.7,
    "avgTokensPerSecond": 119.2,
    "p95TotalMs": 4196
  }
}
```
