# Architecture

> Spanish original, with more detail: [arquitectura.md](../arquitectura.md).

## Overview

```mermaid
flowchart LR
    subgraph Browser
        web["React PWA (web/)<br/>Vite · TanStack Query<br/>IndexedDB for offline sales"]
    end
    subgraph Container["One container"]
        api["ASP.NET Core Web API<br/>+ the React build in wwwroot<br/>+ SignalR hub"]
    end
    db[("SQL Server<br/>Row-Level Security")]

    web -- "HTTPS /api/*<br/>JWT in Authorization<br/>refresh token in a cookie" --> api
    web -- "WebSocket /hubs/pharmacy" --> api
    api -- "EF Core" --> db
```

In production a **single container** serves the API and the React app from the same origin. That lets the refresh cookie be `SameSite=Strict` without CORS ([ADR 0019](../adr/0019-un-contenedor-para-api-y-frontend.md)). Migrations run from a separate image before the app is deployed; the app never migrates at startup, and its database user cannot change the schema.

In development, Vite serves the frontend on port 5173 and proxies `/api`, `/hubs` and `/health` to the API, so the browser also sees one origin.

## Clean Architecture: four projects and one rule

```mermaid
flowchart TB
    Api["<b>Api</b><br/>controllers, authorization, HTTP errors"]
    Infrastructure["<b>Infrastructure</b><br/>EF Core, repositories, Identity, JWT, clock"]
    Application["<b>Application</b><br/>use cases (MediatR), interfaces, DTOs"]
    Domain["<b>Domain</b><br/>entities and business rules"]

    Api --> Infrastructure
    Api --> Application
    Infrastructure --> Application
    Application --> Domain
```

**Dependencies always point inwards.** `Domain` knows nothing else. `Application` knows `Domain` and declares **interfaces** (`IProductRepository`, `IClock`, `ICurrentUser`…) that the outer layers implement. As a result:

- **Business rules are tested without a database.** The real cost of a purchase line, the cash difference at closing or the FEFO allocation are domain tests that run in milliseconds.
- **The offline point of sale reuses the domain's rules.** The server records an offline sale through `Sale.RecordFromCounter`, the same model that validates an online sale.
- **Outer technology can change without touching the rules.**

| Project | Contains | Must not contain |
|---|---|---|
| `Farmacia.Domain` | Entities, value objects (`Nit`), domain services (`FefoAllocator`), `DomainException` | EF Core, persistence attributes, `DateTime.Now`, HTTP |
| `Farmacia.Application` | One use case per action (command or query + handler), DTOs, repository and service interfaces | EF Core, SQL, `HttpContext` |
| `Farmacia.Infrastructure` | `FarmaciaDbContext`, Fluent API configurations, migrations, repositories, Identity, JWT issuing, `ColombiaClock` | Business rules |
| `Farmacia.Api` | Thin controllers, authorization policies, exception-to-HTTP translation, OpenAPI | Business logic or queries |

## The path of a request

A cashier closes their shift (`POST /api/cash-sessions/{id}/close`):

```mermaid
sequenceDiagram
    autonumber
    participant W as React
    participant C as CashSessionsController
    participant M as MediatR
    participant H as CloseCashSessionHandler
    participant R as ICashSessionRepository
    participant D as CashSession (domain)
    participant U as IUnitOfWork
    participant DB as SQL Server

    W->>C: POST /close { countedCash } + JWT
    Note over C: middleware validates the JWT<br/>and the OperateCash policy
    C->>M: Send(CloseCashSessionCommand)
    M->>H: Handle
    H->>R: GetByIdAsync(pharmacyId from the token, id)
    R->>DB: SELECT ... WHERE PharmacyId = @p
    H->>H: Did this user open it, or is it the owner? If not: 403
    H->>D: Close(counted, cash from sales, user, time)
    Note over D: validates; computes expected and difference
    H->>U: SaveChangesAsync()
    U->>DB: UPDATE (with RowVersion)
    H-->>C: CashSessionDto
    C-->>W: 200 OK
```

1. **Controllers have no logic.** They build the command and send it with `ISender`.
2. **The pharmacy and the user never come from the request body.** They come from the signed JWT, through `ICurrentPharmacy` and `ICurrentUser`.
3. **Model rules live in the domain** (`CashSession.Close`). Rules that depend on who is asking or on other data live in the handler.
4. **One use case, one `SaveChanges`, one transaction.** Confirming a purchase saves the purchase, its batches and their ledger rows together, or nothing.

## CQRS with MediatR

Each action is a class: a **command** when it changes data (`ConfirmPurchaseCommand`), a **query** when it only reads (`GetCurrentCashSessionQuery`). Its handler sits in the same file, and files are grouped by feature rather than by technical type:

```
Application/Purchases/ConfirmPurchase/ConfirmPurchase.cs   ← command + handler together
```

A MediatR pipeline behavior publishes real-time notices only after a use case succeeds ([ADR 0017](../adr/0017-tiempo-real-con-avisos-delgados.md)).

## Errors: from exception to HTTP

Inner layers throw meaningful exceptions, and `ProblemDetailsExceptionHandler` turns them into [ProblemDetails (RFC 9457)](https://www.rfc-editor.org/rfc/rfc9457) responses:

| Exception | Thrown when | HTTP |
|---|---|---|
| `DomainException` | A model rule is broken | 400 |
| `ValidationException` | The request makes no sense (e.g. the supplier does not exist) | 400 |
| `UnauthorizedException` | Invalid credentials or session | 401 |
| `ForbiddenException` | The action is not this user's to take (e.g. closing another cashier's shift) | 403 |
| `NotFoundException` | It does not exist **in this pharmacy** | 404 |
| `ConflictException` | It clashes with existing data: duplicate, concurrency, a shift already open | 409 |
| Anything else | Unexpected | 500, with no internal details |

Messages are in Spanish because the end user reads them.

## Cross-cutting decisions

- **Guid v7 ids generated in the domain**, not by the database, so the offline point of sale can create records without collisions ([ADR 0002](../adr/0002-ids-guid-v7-en-el-dominio.md)). Known trade-off: SQL Server sorts `uniqueidentifier` by its last bytes, so v7 ids still fragment the clustered index. That is negligible at the scale of a pharmacy.
- **`PharmacyId` on every business entity from day one**, before multi-tenancy was built ([ADR 0003](../adr/0003-pharmacyid-desde-el-inicio.md)).
- **Time comes from `IClock`**, fixed to Colombia (UTC−5, no daylight saving). Neither the domain nor the client decides what "now" is.
- **Optimistic concurrency with `RowVersion`** on batches, purchases, cash sessions and credit accounts. Of two simultaneous operations on the same thing, the second gets a 409.
- **Unique indexes are the last line of defense.** The use case checks first to give a clear message, but two simultaneous requests can both pass that check, and the database rejects the second.
- **Gap-free document numbers** come from one `MERGE … WITH (HOLDLOCK) … OUTPUT` statement inside the sale's transaction. A concurrent sale waits, and a failed sale does not consume its number.
- **Stock lives in batches, and every change writes a ledger row in the same transaction** ([ADR 0007](../adr/0007-lotes-kardex-y-fefo.md)). Sales take the batch that expires first (FEFO).

## Tests

| Project | What | How |
|---|---|---|
| `Farmacia.Domain.Tests` | Business rules | Plain unit tests |
| `Farmacia.Application.Tests` | Use cases | In-memory fake repositories |
| `Farmacia.Infrastructure.Tests` | Persistence, concurrency, Row-Level Security | Testcontainers: a disposable SQL Server with the real migrations |
| `Farmacia.Api.Tests` | The whole API over HTTP, including tenant isolation and SignalR | `WebApplicationFactory` + Testcontainers |
| `web` (Vitest) | HTTP client, offline queue, payment rules, permissions | Pure functions and injected storage |
| `e2e` (Playwright) | The production containers in a real browser, including selling offline | API-seeded data, one pharmacy per test |

Every important rule was deliberately broken once to prove its tests fail (mutation testing). Some examples:

- a store-credit policy that lets the cashier grant credit;
- sending the offline queue unsorted;
- a refresh that ignores deactivated users;
- a counter that advances by one instead of by a block.
