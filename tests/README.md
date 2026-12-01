# tests

| Where | What |
|---|---|
| `tests/e2e/e2e_test.py` | **Real end-to-end test** (no mocks): published server on the LAN + real llama.cpp + real model + clients (incl. one inside WSL). `--offline-sim` cuts the server's internet. Writes `DOCS/evidence/`. |
| `BACKEND/tests/UnitTests` | 81 .NET unit tests (domain rules, pairing, queue, downloads, mDNS, runtime arguments, …) |
| `BACKEND/tests/IntegrationTests` | 33 .NET integration tests (real HTTP pipeline + SQLite, scripted runtime) |
| `DASHBOARD/src/shared/shared.test.ts` | 6 front-end tests (SSE parser, safe formatting) |

```powershell
dotnet test LocalAiServer.slnx
cd DASHBOARD ; npm test ; cd ..
dotnet publish BACKEND/src/Api -c Release -o artifacts/server
python tests/e2e/e2e_test.py              # add --offline-sim, --skip-wsl, --keep-running as needed
```

Details: [DOCS/TESTING.md](../DOCS/TESTING.md).
