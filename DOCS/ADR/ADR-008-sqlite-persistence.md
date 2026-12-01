# ADR-008: SQLite persistence

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

A desktop-hosted server needs durable state (paired devices, settings, conversations, audit history, usage metrics, model metadata) with
zero administration and no separate database service.

## Decision

- One SQLite file `%LOCALAPPDATA%\LocalAIServer\data.db` via `Microsoft.Data.Sqlite`, **WAL** journal mode (the dashboard reads while a
  chat writes), `busy_timeout` 5 s, foreign keys on.
- Numbered migrations applied at start inside a transaction and recorded in `schema_version`.
- Tables: `devices`, `settings`, `conversations`, `messages` (cascade delete), `audit_events`, `usage_records`, `model_installs`,
  `server_state`.
- Hand-written parameterised SQL in repository classes (no ORM): the schema is small and the SQL stays visible to readers.
- Secrets are never stored: token **hashes** only; pairing secrets live in memory only. Model files live on disk, not in the database.

## Alternatives rejected

- *PostgreSQL / SQL Server* — a service to install and run; violates "works like a normal application".
- *JSON files* — no transactions or concurrent readers; history queries would be manual.
- *EF Core* — migrations tooling and change tracking are more machinery than eight tables need.

## Consequences

- Integration tests use real SQLite files in a temp folder; a test reads the raw database and WAL bytes to prove no token is stored.
