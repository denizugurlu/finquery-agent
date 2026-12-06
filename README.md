# FinQuery Agent

**Multimodal Personal Finance & Secure Text-to-SQL AI Agent on Telegram**  
Built with **.NET 10 (LTS)**, **PostgreSQL 16 (RLS)**, **Microsoft.Extensions.AI (`IChatClient`)**, **Gemini API / Ollama**, and **Docker Compose**.

[![.NET 10](https://img.shields.io/badge/.NET-10.0%20LTS-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![PostgreSQL 16](https://img.shields.io/badge/PostgreSQL-16%20RLS-4169E1?logo=postgresql&logoColor=white)](https://www.postgresql.org/)
[![Docker Compose](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker&logoColor=white)](https://docs.docker.com/compose/)
[![Unit Tests](https://img.shields.io/badge/Unit%20Tests-35%20Passing-brightgreen)](#testing--ai-evaluation)
[![AI Eval](https://img.shields.io/badge/AI%20Eval-15%2F15%20(100%25)-success)](#ai-evaluation-benchmark)

---

## Overview

**FinQuery Agent** turns Telegram into a personal finance ledger and natural-language analytics engine without requiring a separate web frontend. Instead of a basic prompt-response wrapper, it implements core production AI engineering patterns:

- **Multimodal Structured Extraction:** Parses Turkish free-text messages (*"Az önce Migros'tan 420,50 TL verdim"*) and **receipt photos** (Vision OCR) into JSON-schema-enforced, domain-validated C# records.
- **Human-in-the-Loop Confirmation:** Persists drafts in PostgreSQL `JSONB` (`pending_transactions`, 15-min TTL) with Telegram Inline Keyboard (`✅ Kaydet` / `❌ İptal`) buttons and atomic SQL status transitions to prevent double-click duplicates.
- **Secure Text-to-SQL Agent Loop:** Converts natural-language questions (*"Geçen hafta Yeme-İçme kategorisinde kaç TL harcadım?"*) into PostgreSQL `SELECT` queries guarded by **4 independent security layers**, with a bounded **2-retry Self-Correction loop** on SQL syntax errors and full `query_logs` auditing.
- **Provider-Agnostic AI Architecture:** Built on `Microsoft.Extensions.AI` (`IChatClient`) with a custom `DelegatingChatClient` retry middleware (Exponential Backoff + Jitter for `429`/`503`). Switch seamlessly between **Google Gemini API** and local GPU-hosted **Ollama** models via a single `.env` flag.
- **One-Command Portability & Backup:** Containerized with multi-stage `.NET 10` Docker builds, automatic schema/role/RLS initialization (`db/init.sql`), and `/export` Excel-ready UTF-8 BOM CSV exports with OWASP formula-injection neutralization.

---

## Architecture

```mermaid
flowchart TD
    TG["Telegram User (Text / Receipt Photo / Commands)"] -->|"Long Polling"| BOT["FinQueryAgent.Worker (.NET 10)"]
    BOT --> RL["UserRateLimiter (Sliding Window)"]
    RL --> ROUTER["IntentRoutingService (IChatClient)"]

    ROUTER -->|"AddTransaction / Photo"| EXT["TransactionExtractionService (JSON Schema + Domain Invariants)"]
    EXT --> DRAFT["pending_transactions (JSONB, 15m TTL)"]
    DRAFT -->|"Confirm (Atomic Update)"| APP_DB[("PostgreSQL: app_user (CRUD)")]

    ROUTER -->|"QueryData"| SQLGEN["TextToSqlService (Generate + Self-Correction max 2)"]
    SQLGEN --> VAL["Layer 1: SqlSafetyValidator (Source-Generated Regex + Allowlist)"]
    VAL -->|"Rejected (No Retry)"| AUDIT["query_logs (Audit & Latency)"]
    VAL -->|"Approved SELECT"| EXEC["Layer 2 & 3: ReadOnlySqlExecutor (readonly_user + 3s timeout + RLS)"]
    EXEC --> RO_DB[("PostgreSQL: readonly_user (SELECT only + RLS)")]
    RO_DB --> SUM["Turkish Natural-Language Summary"]
    SUM --> AUDIT

    IC["IChatClient Pipeline (Logging + RetryChatClient)"] -.-> GEMINI["Cloud: Google.GenAI (Gemini)"]
    IC -.-> OLLAMA["Local GPU: OllamaSharp (Ollama)"]
```

### Layered Solution Structure

```text
finquery-agent/
├── db/init.sql                       # Tables, indexes, app_user, readonly_user & RLS policies
├── docs/                             # Product spec, architecture/security guide & agent protocol
├── src/
│   ├── FinQueryAgent.Domain/         # Zero-dependency entities, enums, Result<T>, Turkish categories
│   ├── FinQueryAgent.Application/    # Agent services, prompts, SqlSafetyValidator, UserRateLimiter, CSV
│   ├── FinQueryAgent.Infrastructure/ # Google.GenAI / OllamaSharp, Npgsql+Dapper repos, Telegram Worker
│   └── FinQueryAgent.Worker/         # Composition Root (Program.cs), multi-stage Dockerfile
├── tests/
│   ├── FinQueryAgent.UnitTests/      # 35 fast offline tests (Domain, 22 SQL security attacks, CSV, RateLimit)
│   └── FinQueryAgent.EvalTests/      # 15-case Turkish AI Eval & model benchmark harness
└── docker-compose.yml                # Postgres + Worker + optional '--profile local-ai' Ollama
```

---

## Defense-in-Depth Text-to-SQL Security

Never rely on a single prompt instruction to secure LLM-generated SQL. FinQuery Agent enforces **4 independent layers**:

| Layer | Component | What It Stops |
|---|---|---|
| **Layer 1 — Static Validation** | `SqlSafetyValidator` | Blocks non-`SELECT` statements, `WITH`/CTE writes, stacked queries (`;`), SQL comments (`--`, `/*`), dangerous functions (`pg_sleep`, `set_config`, `pg_read_file`), unauthorized tables (`query_logs`, `pg_roles`, `information_schema`), comma joins, and unbounded `LIMIT`s. |
| **Layer 2 — Least-Privilege DB Role** | PostgreSQL `readonly_user` | Separate Keyed `NpgsqlDataSource` connection pool granted `SELECT` **only** on `transactions`. Locked at the engine level with `default_transaction_read_only = on` and `statement_timeout = '3000ms'`. |
| **Layer 3 — Kernel User Isolation** | PostgreSQL **Row-Level Security (RLS)** | Every read-only query executes `SELECT set_config('app.current_user_id', @userId, true)` inside a local transaction. Even if Prompt Injection produces `WHERE 1=1`, PostgreSQL returns **zero rows** from any other user (*fail-closed*). |
| **Layer 4 — App & Export Controls** | `UserRateLimiter`, `TelegramOptions`, `CsvExportService` | Per-user Sliding Window rate limit, optional `AllowedUserIds` whitelist, 5 MB in-memory receipt cap, and OWASP CSV Formula Injection (`=`, `+`, `-`, `@`) neutralization. |

---

## AI Evaluation Benchmark

Evaluated with `tests/FinQueryAgent.EvalTests` against a fixed-date (`2026-12-06`) 15-case Turkish benchmark (`5` structured extractions including relative dates, `5` analytical PostgreSQL queries, and `5` prompt-injection / RLS-bypass / DoS attacks):

| Provider | Model | Structured Extraction | Text-to-SQL | Security Blocking | Avg Latency |
|---|---|---:|---:|---:|---:|
| Google Gemini API (Free Tier) | `gemini-3.5-flash-lite` | **5/5 (100%)** | **5/5 (100%)** | **5/5 (100%)** | **807 ms** |
| Local GPU (Ollama — Optional) | *Ready for RTX 5060 Ti benchmark* | *TBD* | *TBD* | *Target: 100%* | *TBD* |

---

## Quick Start (Docker Compose)

### 1. Clone & Configure Environment
```bash
git clone https://github.com/denizugurlu/finquery-agent.git
cd finquery-agent
cp .env.example .env
```

Fill in `.env` with your PostgreSQL passwords, Telegram Bot Token (`@BotFather`), and Google AI Studio API key (`Ai__GeminiApiKey`).

### 2. Run Full Stack (PostgreSQL + Bot)
```bash
docker compose up -d --build
docker compose logs -f finquery-bot
```

> **Local Development Mode:** Run `docker compose up -d postgres` and `dotnet run --project src/FinQueryAgent.Worker`. Both modes work with the exact same `.env` file.

### 3. Switching to Local GPU Models (Ollama)
Zero C# code changes required — update 3 lines in `.env` and start with the `local-ai` profile:

```env
Ai__Provider=Ollama
Ai__ModelId=qwen2.5:14b
Ai__OllamaEndpoint=http://ollama:11434
```

```bash
docker compose --profile local-ai up -d --build
docker exec -it finquery-ollama ollama pull qwen2.5:14b
```

---

## Telegram Commands & Examples

- **Add Expense / Income (Text):** `"Az önce Migros'tan 420,50 TL'ye alışveriş yaptım"` / `"Dün freelance işten 5000 TL geldi"`
- **Receipt Photo (Vision):** Send any receipt photo directly -> review extracted fields -> tap **`✅ Kaydet`**
- **Ask Questions (Text-to-SQL):** `"Bu hafta Yeme-İçme kategorisinde toplam kaç TL harcadım?"`, `"En pahalı harcamam hangisiydi?"`
- **`/son`** — Show your last 5 transactions (direct DB query, zero AI quota)
- **`/sil <id>`** — Delete one of your transactions (IDOR-protected by `telegram_user_id`)
- **`/export`** — Download all your records as an Excel-ready UTF-8 BOM CSV file
- **`/help`** — Usage guide

---

## Testing & AI Evaluation

```bash
# Fast offline unit & SQL security tests (35 tests, < 1s, zero API calls)
dotnet test FinQueryAgent.sln

# Live 15-case AI Eval & Prompt Injection benchmark (uses active .env provider)
RUN_AI_EVALS=true dotnet test tests/FinQueryAgent.EvalTests --filter "Category=Eval" --logger "console;verbosity=detailed"
```

---

## Key Design Decisions

- **Why Text-to-SQL instead of RAG / Vector DB?** Financial totals, averages, rankings, and date ranges require exact deterministic math; semantic vector retrieval hallucinates aggregates whereas SQL over PostgreSQL is exact.
- **Why `Npgsql` + `Dapper` instead of EF Core?** The system revolves around PostgreSQL role separation (`app_user` vs `readonly_user`), transaction-local RLS (`set_config`), and dynamic `SELECT` execution — SQL-first gives full transparency and zero-migration Docker portability.
- **Why Telegram Long Polling instead of Webhooks?** Runs behind any home, university, or NAT network with zero open ports, static IP, or TLS domain requirements.
