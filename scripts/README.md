# scripts

| File | Purpose |
|---|---|
| `localai_client.py` | Command-line LAN client, Python 3.9+ standard library only: `discover` (mDNS), `pair <code or QR link>`, `ask`, `chat`, `openai`. Saves the device token in `~/.localai_client.json` (override with `LOCALAI_CLIENT_CONFIG`). Works from any OS on the network. |
| `build.ps1` | Build the dashboard, run tests, publish the self-contained Local Hub, optionally bundle the verified engine (`-BundleEngine`), zip the package. |
| `install.ps1` | Per-user install from the package: copy, shortcuts, Apps entry, firewall rule (asks for elevation once), launch. |
| `uninstall.ps1` | Remove the app; `-RemoveData` also deletes models, devices and history. Stops only our own `llama-server`. |

The real end-to-end test lives in [`tests/e2e`](../tests/README.md).
