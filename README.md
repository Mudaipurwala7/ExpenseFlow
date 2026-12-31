# ExpenseFlow

Expense claims and approval workflow Web API built with **.NET 10 (LTS)**, **EF Core 10** and **SQL Server 2022**, structured as Clean Architecture.

**Status: Milestone 3** — idempotent claim submission and stored-procedure reports, on top of JWT authentication, the approval workflow and optimistic concurrency.

## Architecture

```
src/
  ExpenseFlow.Domain          Entities, enums, invariants. No package or project references.
  ExpenseFlow.Application     DTOs, validation, services, Result<T>, persistence interfaces. No EF Core or Dapper.
  ExpenseFlow.Infrastructure  EF Core DbContext, migrations, repositories, Dapper reports, idempotency store, dev seeder.
  ExpenseFlow.Api             Controllers, DI wiring, ProblemDetails error handling, OpenAPI + Scalar, health check.
tests/
  ExpenseFlow.IntegrationTests   xUnit v3 project, wired to the API, no tests yet.
```

Dependencies point inwards: `Api → Infrastructure → Application → Domain`.

A few decisions worth knowing about:

- **Totals are never trusted from the client.** `ExpenseClaim.Submit` computes `TotalAmount` from the line items; a `totalAmount` in the request body is ignored.
- **One transaction per submission.** The claim, its line items and the first audit row are written by a single `SaveChanges`.
- **Reference numbers** (`EXP-2026-0001`) come from a SQL Server sequence, so concurrent requests can never get the same number. Numbers may have gaps and do not restart each year.
- **EF Core for the workflow, Dapper for reports.** The reports are T-SQL stored procedures (CTEs, window functions) deployed by an EF Core migration and called through Dapper.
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
- Expired rows are replaced when their key is reused, but nothing deletes the others yet.

## Reports

Managers get their own department; asking for another returns `403`. Finance admins get all departments or the one they ask for.

**Department spend** counts claims in the UTC month they were created in. Currencies are never added together: each department has one row per currency. `remainingBudget` and `budgetUtilizationPct` are filled only in the row that matches the department's `BudgetCurrency` (default `USD`) and are `null` elsewhere.

**Aging queue** shows how long each open claim has waited since it was created, with its position in the department's queue and a bucket: `0-24h`, `1-3d`, `3-7d` or `7d+`.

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

```powershell
dotnet test --solution ExpenseFlow.slnx
```

## Roadmap

- **Milestone 1** — foundation, schema, submit/list/read claims
- **Milestone 2** — JWT authentication, role-based access, approval workflow, optimistic concurrency
- **Milestone 3** — idempotency for writes, stored-procedure reports with Dapper *(this milestone)*
- **Milestone 4** — outbox and background workers
