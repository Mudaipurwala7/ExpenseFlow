# ExpenseFlow

Expense claims and approval workflow Web API built with **.NET 10 (LTS)**, **EF Core 10** and **SQL Server 2022**, structured as Clean Architecture.

**Status: Milestone 1** — foundation and the first vertical slice (submit, list and read expense claims).

## Architecture

```
src/
  ExpenseFlow.Domain          Entities, enums, invariants. No package or project references.
  ExpenseFlow.Application     DTOs, validation, services, Result<T>, persistence interfaces. No EF Core.
  ExpenseFlow.Infrastructure  EF Core DbContext, entity configurations, migrations, repositories, dev seeder.
  ExpenseFlow.Api             Controllers, DI wiring, ProblemDetails error handling, OpenAPI + Scalar, health check.
tests/
  ExpenseFlow.IntegrationTests   xUnit v3 project, wired to the API, no tests yet.
```

Dependencies point inwards: `Api → Infrastructure → Application → Domain`.

A few decisions worth knowing about:

- **Totals are never trusted from the client.** `ExpenseClaim.Submit` computes `TotalAmount` from the line items; a `totalAmount` in the request body is ignored.
- **One transaction per submission.** The claim, its line items and the first audit row are written by a single `SaveChanges`.
- **Reference numbers** (`EXP-2026-0001`) come from a SQL Server sequence, so concurrent requests can never get the same number. Numbers may have gaps and do not restart each year.
- **Reads are projections.** List and detail queries use `AsNoTracking()` and `Select(...)` straight to DTOs.
- **Errors are RFC 7807** `application/problem+json`, including validation errors keyed by field path.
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

# 4. Restore tools, build, create the database
dotnet tool restore
dotnet build ExpenseFlow.slnx
dotnet ef database update -p src/ExpenseFlow.Infrastructure -s src/ExpenseFlow.Api

# 5. Run
dotnet run --project src/ExpenseFlow.Api
```

The API listens on **http://localhost:5080**. In the Development environment it also applies pending migrations on start-up and seeds 2 departments, 3 users and 3 sample claims. Seeding is idempotent.

| URL | What |
|---|---|
| http://localhost:5080/scalar | Interactive API reference (Development only) |
| http://localhost:5080/openapi/v1.json | OpenAPI document (Development only) |
| http://localhost:5080/health | `200 Healthy` / `503 Unhealthy`, based on a live SQL Server connection |

To connect with SSMS or Azure Data Studio: server `localhost,14333`, login `sa`, the password from `.env`, "Trust server certificate" on.

## Endpoints

| Method | Route | Description |
|---|---|---|
| `POST` | `/api/expenses` | Submit a claim. `201 Created` with a `Location` header, or `400` with field errors. |
| `GET` | `/api/expenses` | List claims, newest first. Query: `status`, `departmentId`, `page` (default 1), `pageSize` (default 20, max 100). |
| `GET` | `/api/expenses/{id}` | One claim with line items and audit trail, or `404`. |

Example, using the seeded employee:

```powershell
curl.exe -i -X POST http://localhost:5080/api/expenses -H "Content-Type: application/json" -d '{\"submittedByUserId\":\"aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa1\",\"title\":\"Client visit\",\"currency\":\"USD\",\"lineItems\":[{\"category\":\"Travel\",\"description\":\"Train\",\"amount\":120.50,\"expenseDate\":\"2026-12-20\"}]}'
```

Until authentication arrives in Milestone 2, the submitting user is named in the request body. The claim is filed under that user's department.

Seeded users:

| Role | Id |
|---|---|
| Employee | `aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa1` |
| Manager | `aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa2` |
| FinanceAdmin | `aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa3` |

Categories: `Travel`, `Meals`, `Accommodation`, `Supplies`, `Software`, `Training`, `Other`.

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

- **Milestone 1** — foundation, schema, submit/list/read claims *(this milestone)*
- **Milestone 2** — JWT authentication and role-based approval endpoints
- **Milestone 3** — idempotency for writes, reporting queries with Dapper
- **Milestone 4** — outbox and background workers
