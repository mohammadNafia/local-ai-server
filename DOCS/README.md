# Documentation

Start with the root [README](../README.md) (five-minute overview), then:

| Document | For |
|---|---|
| [ARCHITECTURE.md](ARCHITECTURE.md) | system view, request path, components, sequence diagrams (pairing, chat, model install, streaming), state machine, data, ports |
| [CLEAN_ARCHITECTURE.md](CLEAN_ARCHITECTURE.md) | layers, ports and implementations, how the dependency rule is enforced |
| [LOCAL_AI.md](LOCAL_AI.md) | the embedded llama.cpp engine, hardware detection, recommendation, date context, context trimming, measured performance |
| [NETWORKING.md](NETWORKING.md) | ports, discovery (QR, mDNS, `local-ai.local`), firewall, offline operation |
| [SECURITY.md](SECURITY.md) | threats, controls, tests that prove them, known limitations |
| [DEVICE_PAIRING.md](DEVICE_PAIRING.md) | the pairing experience and protocol, rules, errors, revocation |
| [MODEL_MANAGEMENT.md](MODEL_MANAGEMENT.md) | catalog, download/verify/repair/remove/select, integrity |
| [API.md](API.md) · [openapi.json](openapi.json) | every endpoint, SSE events, OpenAI compatibility, status codes |
| [INSTALLATION.md](INSTALLATION.md) | user install, developer setup, configuration, packaging |
| [TROUBLESHOOTING.md](TROUBLESHOOTING.md) | symptoms → causes → fixes |
| [TESTING.md](TESTING.md) | the test suites and what each proves |
| [DEMO_GUIDE.md](DEMO_GUIDE.md) | technical walkthrough |
| [UNIVERSITY_DEMO_GUIDE.md](UNIVERSITY_DEMO_GUIDE.md) | the classroom demo script |
| [FINAL_IMPLEMENTATION_REPORT.md](FINAL_IMPLEMENTATION_REPORT.md) | what was built, findings, results, limitations, future work |
| [ADR/](ADR/README.md) | architectural decision records 001–009 |
| [evidence/](evidence/) | end-to-end results (online and offline simulation) |
| [screenshots/](screenshots/) | dashboard, client, Hub window and landing page |

Component READMEs: [BACKEND](../BACKEND/README.md) · [LOCAL-HUB](../LOCAL-HUB/README.md) · [DASHBOARD](../DASHBOARD/README.md) ·
[LANDING-PAGE](../LANDING-PAGE/README.md) · [scripts](../scripts/README.md) · [tests](../tests/README.md).
