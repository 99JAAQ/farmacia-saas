# Design decisions

> The full architecture decision records (context, decision, alternatives and consequences) are in Spanish in [`docs/adr/`](../adr/README.md). Here is what each one decided and why, in a few lines.

An ADR is written when a decision is made and is never rewritten afterwards; a later decision that changes it gets a new ADR. Two of them were changed that way: 0009 by 0010, and 0017 by 0018.

## Foundations

**[0001](../adr/0001-clean-architecture-y-cqrs.md) · Clean Architecture with CQRS (MediatR) and one repository per aggregate.**
Four projects with dependencies pointing inwards. Each use case is a MediatR command or query, grouped by feature. Application reaches data through one repository per aggregate plus `IUnitOfWork`, and does not reference EF Core.
*Why:* the business rules had to be testable without a database and reusable by an offline point of sale later.

**[0002](../adr/0002-ids-guid-v7-en-el-dominio.md) · Guid v7 ids generated in the domain.**
Ids come from `Guid.CreateVersion7()` in the entity's constructor, not from the database.
*Why:* an offline register must create records that never collide when they sync. Version 7 is time-ordered, unlike v4.
*Trade-off:* SQL Server sorts `uniqueidentifier` by its last bytes, so the clustered index still fragments; that is negligible at this scale.

**[0003](../adr/0003-pharmacyid-desde-el-inicio.md) · `PharmacyId` on every entity from day one, taken from the JWT.**
Every business entity inherits from `TenantEntity`. The request's pharmacy comes only from the signed token, repositories always receive it, and another pharmacy's resource answers 404.
*Why:* adding multi-tenancy to a finished single-tenant model means painful migrations and easy-to-miss queries.

**[0004](../adr/0004-mediatr-community.md) · MediatR 14, Community edition.**
Free under USD 5M in revenue; the license key lives in user-secrets.
*Why:* 12.5 is the last Apache-licensed version, but it no longer gets patches.

**[0005](../adr/0005-sql-server-ef-core-testcontainers.md) · SQL Server in Docker, EF Core with the Fluent API, and Testcontainers.**
The domain has no persistence attributes. Migrations are versioned in the repository. Integration tests run against a disposable SQL Server with the real migrations, and each assertion reads through a fresh `DbContext`.
*Why:* in-memory providers do not reproduce transactions, concurrency tokens, unique indexes or Row-Level Security, and those are exactly what needed testing.

**[0006](../adr/0006-jwt-propio-y-refresh-en-cookie.md) · Our own JWT, with a rotating refresh token in an HttpOnly cookie.**
A 15-minute access token kept in memory only. A 64-byte refresh token, stored as SHA-256, rotated on every use and sent only in a `SameSite=Strict` cookie. Reusing a rotated token revokes the whole session family.
*Why:* `MapIdentityApi` does not issue JWTs. Storing tokens in `localStorage` exposes them to XSS.

## The pharmacy's business

**[0007](../adr/0007-lotes-kardex-y-fefo.md) · Stock per batch as its own aggregate, with a stock ledger and FEFO.**
The quantity lives in `Batch`, and every change writes a `StockMovement` in the same transaction. `FefoAllocator` only plans which batches a sale takes; whoever sells applies `Batch.Sell`. There is no `CHECK (Quantity >= 0)` in the database.
*Why:* pharmacies must track expirations and sell what expires first. Offline sync may leave stock negative and flag it (ADR 0021).

**[0008](../adr/0008-caja-por-turnos-con-conteo-a-ciegas.md) · Cash register by shifts, one open shift, blind count.**
A filtered unique index allows one open shift per pharmacy. Only the cashier who opened it works in it. When closing, the cashier counts without seeing the expected amount, which the API withholds until the shift closes.
*Why:* a blind count is the standard way to catch cash differences honestly. The shift does not add up its sales one by one, because every sale would contend for the same row.

**[0009](../adr/0009-devoluciones-como-documento-aparte.md) · Returns as a separate document.** *(Changed by 0010.)*
A `SaleReturn` has its own number, and the sale is never modified. Returns go by line and quantity. Each line either goes back to its batch (latest-expiring first, the reverse of FEFO) or is discarded. The refund is in cash, from the returning cashier's shift.
*Why:* a printed ticket is a closed document; what is left to return is computed from it.

**[0010](../adr/0010-fiado-con-cuenta-cupo-y-abonos.md) · Store credit with an account per customer, a limit, and payments against the balance.**
The owner enables credit per customer with a limit. The balance is stored, and every change writes an entry, the same pattern as the stock ledger. "Credit" is one more payment method, combinable with the others. Payments apply to the balance, not to specific tickets. A `RowVersion` protects the limit under concurrent sales. Returning something sold on credit first reduces the debt.
*Why:* this is how the neighbourhood credit notebook already works, and payments rarely match one ticket.

**[0011](../adr/0011-catalogo-desactivar-y-precio-actual.md) · Products are deactivated, never deleted; only the current price is stored.**
Each sale copies the price of the moment, so a price change applies only to later sales. Changing a presentation's conversion factor is allowed, because stock is kept in base units.
*Why:* sales, purchases and the ledger reference products, and price history is already in the sales.

**[0012](../adr/0012-inventario-bajas-y-ajustes-por-lote.md) · Write-offs and count adjustments per batch, and a ledger that records who did each movement.**
Expired batches are written off whole; a count adjustment sets the batch to what was counted, with a mandatory reason. Every `StockMovement` stores the user who caused it.
*Why:* stock lives in batches, and a ledger without names cannot answer "who moved this?".

**[0013](../adr/0013-cuentas-por-pagar-por-factura.md) · Accounts payable per invoice, outside the cash register, owner only.**
Payments are children of the `Purchase` aggregate. The amount paid is a stored column, so every payment updates the purchase row and its `RowVersion`. A test showed that, without this, two simultaneous payments could pay more than the balance.
*Why:* suppliers manage invoices with due dates, the opposite of store credit, where payments go to the balance.

## Multi-tenancy

**[0014](../adr/0014-row-level-security.md) · SQL Server Row-Level Security as a second line of isolation.**
A predicate function and a security policy (`FILTER`, `BLOCK AFTER INSERT`, `BLOCK AFTER UPDATE`) cover every table with `PharmacyId`. An EF Core connection interceptor always sets both session keys, read-only: the token's pharmacy (or NULL) and the bypass flag (0). Only seeding, test setup, pharmacy creation and the demo reset may bypass it, and a convention test enforces that.
*Why:* repository filters depend on every query being right. RLS makes a forgotten `WHERE` or an injected query see only the caller's pharmacy, and an anonymous one see nothing.

**[0015](../adr/0015-alta-de-farmacias-por-el-administrador.md) · Pharmacies are created by a platform administrator; one pharmacy per user.**
`PlatformAdmin` has no pharmacy and no `pharmacy_id` claim. The fallback policy requires that claim, so the administrator gets 403 on every business endpoint. Creating a pharmacy and its owner happens in one transaction.
*Why:* there is no public sign-up for now, and the operator of the platform must not see any pharmacy's data.

**[0016](../adr/0016-usuarios-de-la-farmacia.md) · Pharmacy users: deactivate instead of delete, mandatory temporary passwords, never zero owners.**
A temporary password puts a `pwd_change` claim in the token, and every policy refuses it. Deactivating a user revokes their sessions. An access token already issued lives up to 15 more minutes, accepted so that requests do not query the database.
*Why:* the owner knows the temporary password and must not be able to work as someone else.

## Real time, hosting and deployment

**[0017](../adr/0017-tiempo-real-con-avisos-delgados.md) · Real time with SignalR: thin notices per pharmacy, sent after the commit.** *(Changed by 0018.)*
One hub, one group per pharmacy taken from the token. A notice is a topic and maybe an id, with no data. The browser refetches through REST, and TanStack Query invalidates the affected queries. A MediatR behavior sends the notices only if the use case succeeded. Sending is best effort.
*Why:* one source of truth, and permissions applied where they already are: a cashier never receives costs because a notice carries none.

**[0018](../adr/0018-avisos-desde-lo-que-se-guarda.md) · Notices derived from what was saved, not from each use case.**
An EF Core `SaveChangesInterceptor` maps the entities each successful save wrote to topics. A test fails if any entity in the model is missing from the map.
*Why:* a use case could forget to notify, and adding an entity now forces a decision about what it announces.

**[0019](../adr/0019-un-contenedor-para-api-y-frontend.md) · One container: the API serves the frontend from the same origin.**
A multi-stage Dockerfile. The final image is chiseled (no shell) and runs as a non-root user. The SPA fallback excludes `/api`, `/hubs` and `/health`. `UseRouting()` is called explicitly after the static files; otherwise scripts came back as `index.html`.
*Why:* a same-origin `SameSite=Strict` cookie needs no CORS, and there is one thing to deploy.

**[0020](../adr/0020-despliegue-en-azure-planes-gratuitos.md) · Azure on free tiers, with managed identity and no passwords.**
Container Apps scales to zero; Azure SQL uses its free offer, which pauses instead of billing. Key Vault holds the secrets, and a USD 5 budget sends alerts. The database accepts Entra ID only, and the app's user can read and write but not change the schema. GitHub Actions deploys through OIDC, with Bicep in two passes.
*Why:* a public demo at no cost, with no secret stored anywhere that could leak.

## Offline and the demo

**[0021](../adr/0021-vender-sin-conexion.md) · Selling offline: one local queue for every sale, number blocks per device, the counter as the truth.**
A PWA. Every sale, online or not, goes through an IndexedDB outbox and syncs with an idempotent `PUT`. Devices hold blocks of 50 ticket numbers. Differences become discrepancies for the owner instead of rejected sales. See [Selling offline](offline-sales.md).
*Why:* the pharmacy loses power and internet often, and a rarely used offline path would be the one that breaks unnoticed.

**[0022](../adr/0022-demo-publica.md) · A public demo: enter by role without a password; data regenerated daily.**
A demo pharmacy whose users have reserved `.invalid` emails and unknowable passwords. Its week of data is generated through the domain's own methods, so everything adds up. The first demo login of each day purges and regenerates it, keeping the number counters so registers' blocks stay valid. Demo tokens cannot touch passwords, users or the pharmacy's details. Demo logins are rate-limited per IP.
*Why:* a reviewer should see a working pharmacy in one click, and no visitor should be able to break it for the others. A timer would not run, because the app scales to zero.
