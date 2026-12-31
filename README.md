# ExpenseFlow

[![CI](https://github.com/Mudaipurwala7/ExpenseFlow/actions/workflows/ci.yml/badge.svg)](https://github.com/Mudaipurwala7/ExpenseFlow/actions/workflows/ci.yml)

Expense claims and approval workflow Web API built with **.NET 10 (LTS)**, **EF Core 10** and **SQL Server 2022**, structured as Clean Architecture.

**Status: all 4 milestones complete** — see the [roadmap](#roadmap).

## Architecture

```
src/
  ExpenseFlow.Domain          Entities, enums, invariants. No package or project references.
  ExpenseFlow.Application     DTOs, validation, services, Result<T>, persistence and background-work interfaces. No EF Core or Dapper.
  ExpenseFlow.Infrastructure  EF Core DbContext, migrations, repositories, Dapper queries, idempotency store, outbox, background workers, dev seeder.
  ExpenseFlow.Api             Controllers, DI wiring, ProblemDetails error handling, OpenAPI + Scalar, health check.
tests/
  ExpenseFlow.IntegrationTests   xUnit v3 tests of the whole API against a real SQL Server.
```

Dependencies point inwards: `Api → Infrastructure → Application → Domain`.

How a submitted claim travels through the system:

```
POST /api/expenses ─► ExpenseClaimService ─► ExpenseClaim (domain rules, records an event)
                                                  │
                       one SQL Server transaction ▼
        claim + line items + audit row + outbox message (+ idempotency record)
                                                  │
              OutboxProcessorService (background) ▼
                     IOutboxMessageDispatcher ─► log entry today; email, webhook or broker later
```

A few decisions worth knowing about:

- **Totals are never trusted from the client.** `ExpenseClaim.Submit` computes `TotalAmount` from the line items; a `totalAmount` in the request body is ignored.
- **One transaction per submission.** The claim, its line items and the first audit row are written by a single `SaveChanges`.
- **Reference numbers** (`EXP-2026-0001`) come from a SQL Server sequence, so concurrent requests can never get the same number. Numbers may have gaps and do not restart each year.
- **EF Core for the workflow, Dapper for set-based SQL.** Claims are loaded, changed and saved as aggregates, where change tracking and `rowversion` checks pay off. The reports (stored procedures with CTEs and window functions), outbox claiming and cleanup are plain T-SQL, called through Dapper. EF Core migrations own the whole schema, including the procedures.
- **Events cannot get lost or be made up.** Each status change saves its outbox message in the same transaction, so there is never a claim without its event or an event without its claim.
- **Reads are projections.** List and detail queries use `AsNoTracking()` and `Select(...)` straight to DTOs.
- **Errors are RFC 7807** `application/problem+json`, including 401/403 and validation errors keyed by field path. A `code` field tells apart errors that share a status.
- **Approval rules live in the domain.** `ExpenseClaim` checks role, department, self-approval and status itself; the API policies are only the first gate.
- **Delete behavior:** only `ExpenseClaim → ExpenseLineItems` cascades. Every other foreign key is `Restrict`, which avoids SQL Server's multiple-cascade-path error and keeps audit rows from being deleted with a claim.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (pinned in `global.json`)
- Docker Desktop

## Setup

```powershell
# 1. Choose a SQL Server password
Copy-Item .env.example .env        # then edit .env

# 2. Start SQL Server (host port 14333, so it never clashes with a local instance on 1433)
docker compose up -d
docker inspect -f "{{.State.Health.Status}}" expenseflow-sql    # wait for "healthy"

# 3. Give the API its connection string (stored in user-secrets, outside the repo)
dotnet user-secrets set "ConnectionStrings:ExpenseFlow" "Server=localhost,14333;Database=ExpenseFlow;User Id=sa;Password=<password from .env>;TrustServerCertificate=True;Connect Timeout=5" --project src/ExpenseFlow.Api

# 4. Create a JWT signing key (also user-secrets; at least 32 bytes)
$bytes = New-Object byte[] 48
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
dotnet user-secrets set "Jwt:SigningKey" ([Convert]::ToBase64String($bytes)) --project src/ExpenseFlow.Api
dotnet user-secrets set "Jwt:Issuer" "https://localhost/expenseflow" --project src/ExpenseFlow.Api
dotnet user-secrets set "Jwt:Audience" "expenseflow-api" --project src/ExpenseFlow.Api

# 5. Restore tools, build, create the database
dotnet tool restore
dotnet build ExpenseFlow.slnx
dotnet ef database update -p src/ExpenseFlow.Infrastructure -s src/ExpenseFlow.Api

# 6. Run
dotnet run --project src/ExpenseFlow.Api
```

The API listens on **http://localhost:5080**. In the Development environment it also applies pending migrations on start-up and seeds 2 departments, 4 users and 3 sample claims. Seeding is idempotent.

| URL | What |
|---|---|
| http://localhost:5080/scalar | Interactive API reference (Development only) |
| http://localhost:5080/openapi/v1.json | OpenAPI document (Development only) |
| http://localhost:5080/health | `200 Healthy` / `503 Unhealthy`, based on a live SQL Server connection |

To connect with SSMS or Azure Data Studio: server `localhost,14333`, login `sa`, the password from `.env`, "Trust server certificate" on.

## Signing in

Seeded users, Development only. All share the password `Dev_Passw0rd!`.

| Email | Role | Department |
|---|---|---|
| `emma.employee@expenseflow.local` | Employee | ENG |
| `marcus.manager@expenseflow.local` | Manager | ENG |
| `frank.manager@expenseflow.local` | Manager | FIN |
| `fiona.finance@expenseflow.local` | FinanceAdmin | FIN |

In Scalar, call `POST /api/auth/login`, copy `accessToken` and paste it into the Bearer field. From PowerShell:

```powershell
$login = @{ email = "emma.employee@expenseflow.local"; password = "Dev_Passw0rd!" } | ConvertTo-Json
$tokens = Invoke-RestMethod http://localhost:5080/api/auth/login -Method Post -ContentType "application/json" -Body $login
Invoke-RestMethod http://localhost:5080/api/expenses -Headers @{ Authorization = "Bearer $($tokens.accessToken)" }
```

How tokens behave:

- Access tokens last 15 minutes and are stateless. Logout and role or department changes do not affect ones already issued.
- Refresh tokens last 7 days and work once; each refresh returns a new one. Only their SHA-256 hash is stored.
- Using a refresh token twice revokes the whole session, including the newest token. This also applies to two refreshes sent in parallel, so clients should refresh one at a time.

## Endpoints

| Method | Route | Who | Description |
|---|---|---|---|
| `POST` | `/api/auth/login` | anyone | Returns an access token and a refresh token. |
| `POST` | `/api/auth/refresh` | anyone | Exchanges a refresh token for a new pair. |
| `POST` | `/api/auth/logout` | signed in | Revokes one of your refresh tokens. Always `204`. |
| `POST` | `/api/expenses` | signed in | Submits a claim for yourself, in your department. Optional `Idempotency-Key` header. |
| `GET` | `/api/expenses` | signed in | Lists the claims you may see, newest first. Query: `status`, `departmentId`, `page` (default 1), `pageSize` (default 20, max 100). |
| `GET` | `/api/expenses/{id}` | signed in | One claim with line items and audit trail. `403` if it is outside your scope. |
| `POST` | `/api/expenses/{id}/manager-approve` | Manager | `Submitted` → `ManagerApproved`, own department only. |
| `POST` | `/api/expenses/{id}/finance-approve` | FinanceAdmin | `ManagerApproved` → `FinanceApproved`. |
| `POST` | `/api/expenses/{id}/reject` | Manager, FinanceAdmin | → `Rejected`; `comment` required. Managers: `Submitted` claims of their department. Finance admins: also `ManagerApproved`. |
| `GET` | `/api/reports/department-spend` | Manager, FinanceAdmin | Monthly spend against budget. Query: `year`, `month` (required), `departmentId`, `currency`. |
| `GET` | `/api/reports/aging-queue` | Manager, FinanceAdmin | Claims waiting for approval, oldest first. Query: `departmentId`, `status` (`Submitted` or `ManagerApproved`). |

Employees see their own claims, managers those of their department, finance admins all of them.

Approve and reject take the `rowVersion` last read with the claim:

```json
{ "rowVersion": "AAAAAAAAB9Q=", "comment": "Receipts checked" }
```

If the claim has changed since, the response is `409` with code `concurrency_conflict`. If its status does not allow the step, it is `409` with code `invalid_state_transition`.

**Nobody can approve or reject their own claim.** Manager approval also has to come from the claim's department, so a claim submitted by a department's only manager cannot be approved until that department has a second manager. A finance admin can still reject it.

Categories: `Travel`, `Meals`, `Accommodation`, `Supplies`, `Software`, `Training`, `Other`.

## Safe retries

Send an `Idempotency-Key` header (1–128 characters, for example a UUID) with `POST /api/expenses` and repeat the request with the same key if you get no answer.

| Situation | Response |
|---|---|
| First request | `201` |
| Repeated within 24 hours, same content | The original `201`, `Location` and body, plus `Idempotency-Replayed: true` |
| Same key, different content | `422`, code `idempotency_key_payload_mismatch` |
| The first request is still running | `409`, code `idempotency_in_progress` |

- Keys are case-sensitive and private to each user.
- Content is compared by meaning: JSON formatting, `usd` or `USD`, and `100.5` or `100.50` make no difference. Line item order does.
- A replay shows the claim as it was when created. Fetch the claim to see its current status.
- Requests that fail validation or crash do not use up the key. If the server itself dies mid-request, the key is free again after 2 minutes.
- Expired records are deleted by the [cleanup worker](#background-workers).

## Reports

Managers get their own department; asking for another returns `403`. Finance admins get all departments or the one they ask for.

**Department spend** counts claims in the UTC month they were created in. Currencies are never added together: each department has one row per currency. `remainingBudget` and `budgetUtilizationPct` are filled only in the row that matches the department's `BudgetCurrency` (default `USD`) and are `null` elsewhere.

**Aging queue** shows how long each open claim has waited since it was created, with its position in the department's queue and a bucket: `0-24h`, `1-3d`, `3-7d` or `7d+`.

## Background workers

Both run inside the API and are safe with several instances.

**Outbox.** Every submission, approval and rejection writes a message: `ExpenseClaimSubmitted`, `ExpenseClaimManagerApproved`, `ExpenseClaimFinanceApproved` or `ExpenseClaimRejected`. The worker claims due messages in batches (`UPDLOCK, READPAST, ROWLOCK`) and hands them to `IOutboxMessageDispatcher`. The default one writes a log entry; register your own to send email, call a webhook or publish to a broker.

- A failed delivery is retried after 30 s, 1 min, 2 min and 4 min. After 5 attempts the message is dead-lettered: `DeadLetteredAtUtc` is set and `LastError` says why.
- If an instance dies during a delivery, the message becomes available again after 2 minutes. The attempt counts, so a message that crashes the process cannot do so forever.
- Delivery is **at least once**. Receivers should ignore a message `Id` they have already handled, and use `occurredAtUtc` if order matters.

To retry dead-lettered messages after fixing the cause:

```sql
UPDATE dbo.OutboxMessages
SET DeadLetteredAtUtc = NULL, AttemptCount = 0, NextAttemptAtUtc = SYSUTCDATETIME()
WHERE DeadLetteredAtUtc IS NOT NULL;
```

**Cleanup.** Once an hour, in small batches, deletes:

| Data | Deleted |
|---|---|
| Idempotency records | when they expire |
| Refresh tokens | 7 days after they expired or were revoked |
| Delivered outbox messages | after 30 days |
| Dead-lettered outbox messages | never |

Intervals, batch sizes, retry and retention are set under `BackgroundWorkers` in `appsettings.json`. `BackgroundWorkers:Enabled = false` turns both workers off; messages are still written and wait.

## Database

Add a migration after changing the model:

```powershell
dotnet ef migrations add <Name> -p src/ExpenseFlow.Infrastructure -s src/ExpenseFlow.Api -o Persistence/Migrations
```

Reset the local database completely:

```powershell
docker compose down -v
```

## Tests

The integration tests run the real API against a real SQL Server 2022, because sequences, `rowversion`, collations, locking hints and stored procedures cannot be tested with an in-memory database. With the container from [Setup](#setup) running:

```powershell
dotnet test --solution ExpenseFlow.slnx
```

Each run creates its own database, `ExpenseFlow_IntegrationTests_<random>`, and drops it at the end. Your `ExpenseFlow` database is never used. If the API is running, add `-c Release`, because it locks the Debug build.

The server and login come from the first of these that exists:

1. The environment variable `EXPENSEFLOW_TEST_CONNECTION_STRING`. A database name in it is ignored.
2. `MSSQL_SA_PASSWORD` in `.env`, with `localhost,14333`.
3. The API's user-secrets.

If a run is killed, its database stays behind. This lists leftovers; drop them with `DROP DATABASE [name]`:

```sql
SELECT name FROM sys.databases WHERE name LIKE 'ExpenseFlow[_]IntegrationTests[_]%';
```

[GitHub Actions](.github/workflows/ci.yml) builds and runs the same suite on every pull request and every push to `main`, with SQL Server as a service container.

## Roadmap

- ✅ **Milestone 1** — foundation, schema, submit/list/read claims
- ✅ **Milestone 2** — JWT authentication, role-based access, approval workflow, optimistic concurrency
- ✅ **Milestone 3** — idempotency for writes, stored-procedure reports with Dapper
- ✅ **Milestone 4** — transactional outbox, cleanup worker, integration tests, CI
