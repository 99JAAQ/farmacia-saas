# Security: authentication, authorization and tenant isolation

> Spanish original, with more detail: [seguridad.md](../seguridad.md).

## Summary

| Piece | Decision |
|---|---|
| Users and passwords | ASP.NET Core Identity, core only (users, roles, hashing, lockout) |
| Session | Our own 15-minute JWT + a 7-day refresh token in an HttpOnly cookie |
| Permissions | Named policies (`Policies.cs`) over three pharmacy roles and a platform administrator |
| Tenant isolation | The `PharmacyId` comes from the signed JWT; every repository filters by it, and SQL Server Row-Level Security enforces it in the database |
| Sign-up | None. A platform administrator creates each pharmacy with its owner, and the owner creates the other users with a temporary password they must change |

## Login and session

```mermaid
sequenceDiagram
    participant W as React
    participant A as API
    participant DB as SQL Server

    W->>A: POST /api/auth/login { email, password }
    A->>DB: Identity checks the hash and the lockout
    A->>DB: stores the SHA-256 of the refresh token
    A-->>W: 200 { accessToken } + Set-Cookie farmacia_refresh (HttpOnly)
    Note over W: the access token stays in memory only

    Note over W: 15 minutes later
    W->>A: GET /api/... (expired token)
    A-->>W: 401
    W->>A: POST /api/auth/refresh (the cookie travels by itself)
    A->>DB: rotates the refresh token (the old one is revoked)
    A-->>W: 200 { new accessToken } + new cookie
    W->>A: retries the original request
```

**Access token.**
- The API signs it itself: HS256 with a key of at least 32 bytes, from user-secrets locally and from Key Vault in production. At startup the key is checked for length and for degenerate values.
- It lasts 15 minutes, and the algorithm is pinned.
- Claims: `sub`, `email`, `name`, `pharmacy_id`, `role`.
- The client keeps it **in memory only**, never in `localStorage`, so an injected script finds nothing stored.

**Refresh token.**
- 64 random bytes; only their SHA-256 is stored.
- It travels **only** in the `farmacia_refresh` cookie: `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/api/auth`.
- It is **rotated on every use**.
- **Reusing an already-rotated token revokes its whole family** (every token born from the same login). Reuse only happens when a token was stolen, so both the thief and the victim are signed out. Logging out also revokes the family.

**Login protections.**
- Unknown email and wrong password give the **same message**. When the email does not exist, a dummy hash is verified anyway, so the response time does not reveal which emails are registered.
- Lockout after 5 failed attempts, for 15 minutes.
- Passwords: at least 8 characters, with upper case, lower case and a digit. Length matters more than symbols for someone who types it many times a day.

The frontend's HTTP client refreshes **once** for any number of simultaneous 401s (single-flight) and retries them. A network error does not end the session.

## Users: deactivate, never delete; temporary passwords

- **Deactivating** a user revokes all their refresh tokens, and both login and refresh refuse them. The access token they hold still works for up to 15 minutes; that window was accepted so that requests do not query the database. Users are never deleted, because sales, shifts and the stock ledger reference them.
- **A temporary password** sets `MustChangePassword`, and the token carries the `pwd_change` claim. **Every named policy and the fallback policy refuse that claim** (`PasswordChangedRequirement`). Until the password is changed, the user can only call `/me`, `change-password`, `refresh` and `logout`. The owner knows the temporary password, so the API itself, not just the screen, must stop them from working with someone else's account. A convention test fails if a policy lacks the requirement.
- **Changing your password** asks for the current one, signs out every other session and continues in a new one.
- **Never zero active owners**, and nobody can deactivate themselves or change their own role.

## Roles and named policies

| Role | What for |
|---|---|
| `Owner` | Everything in their pharmacy |
| `Cashier` | Selling and the cash register |
| `StockKeeper` | Receiving purchases and managing inventory |
| `PlatformAdmin` | Creating pharmacies with their owner. Belongs to no pharmacy and sees none of their data ([ADR 0015](../adr/0015-alta-de-farmacias-por-el-administrador.md)) |

Controllers never name roles. They use named policies defined in one place (`src/Farmacia.Api/Authentication/Policies.cs`), such as:

- `OperateCash` (owner and cashier);
- `ReceivePurchases` (owner and stock keeper; it includes reading, because purchases show costs);
- `ManageCredit`, `PaySuppliers` and `ViewDashboard` (owner only).

- **A fallback policy requires an authenticated user of a pharmacy on every endpoint.** A controller that forgets `[Authorize]` stays protected instead of exposed. The platform administrator has no `pharmacy_id`, so every business endpoint answers 403. `SecurityConventionTests` fails if the fallback policy is removed or if a new anonymous endpoint appears.
- **The policy says who may use a resource; the use case says what each user may touch.** Any cashier passes `OperateCash`, but only the cashier who opened a shift can sell in it. The handler decides that from the data and throws `ForbiddenException` (403).
- The frontend mirrors the policies in `permissions.ts` **only to hide menus and buttons**. The API enforces them.

## Tenant isolation, in two layers

1. **Every user belongs to one pharmacy**, carried in the signed JWT's `pharmacy_id` claim. The client cannot change it without breaking the signature.
2. **`ICurrentPharmacy` reads it from the token.** The `PharmacyId` **never** comes from the body or the URL.
3. **Every repository method takes the `PharmacyId` and filters by it.** Isolation is built into the API shape; nobody has to remember it.
4. **A resource of another pharmacy answers 404, never 403.** A 403 would confirm that the id exists.
5. **SQL Server Row-Level Security as a second layer** ([ADR 0014](../adr/0014-row-level-security.md)):
   - On every connection, `TenantSessionInterceptor` writes the token's pharmacy into `SESSION_CONTEXT`, **read-only**. It always sets both keys (`PharmacyId` and `TenantBypass`), so injected SQL cannot set them later.
   - The security policy `tenancy.PharmacyIsolation` filters every business table by that context: `FILTER`, `BLOCK AFTER INSERT` and `BLOCK AFTER UPDATE`.
   - A query that forgets its `WHERE` sees only the token's pharmacy. An anonymous request sees nothing: it **fails closed**. Writing a row for another pharmacy is rejected by the database.

```mermaid
flowchart LR
    T[JWT: pharmacy_id] --> C[ICurrentPharmacy]
    C --> R[Repository: WHERE PharmacyId = ...]
    C --> I[TenantSessionInterceptor]
    I -->|sp_set_session_context, read-only| S[(SQL Server: RLS policy)]
    R --> S
```

Integration tests check RLS directly in the database:

- SQL without a `WHERE`;
- cross-tenant writes;
- injection against the session context;
- connection-pool reuse;
- a test that fails if any table with `PharmacyId` is missing from the policy.

API tests use two pharmacies to prove the isolation over HTTP.

**Who bypasses RLS:** only `TenantDatabaseScope.BypassIsolation()`, used by:

- the development seeder;
- test setup;
- creating pharmacies;
- the demo reset.

A convention test fails if a controller or a use case receives it.

**Outside RLS:** the Identity tables, because login does not know the pharmacy before it finds the user.

**Limit:** RLS protects against bugs and injection, not against someone holding the database credentials. In Azure the app connects with a managed identity whose database user can only read and write. It cannot change the schema or the security policy.

## Real time (SignalR)

- The hub `/hubs/pharmacy` requires a pharmacy user without a temporary password. Each connection joins the group of **its** pharmacy, taken from the token, never from the client.
- **A token in the query string is accepted only on the hub's path.** Browsers cannot send headers when opening a WebSocket, so SignalR sends `?access_token=`. The REST API ignores it, and a test checks that.
- **Notices carry no data:** a topic and sometimes an id. The browser fetches the data through REST with a valid token, so a connection that outlives its token learns nothing ([ADR 0017](../adr/0017-tiempo-real-con-avisos-delgados.md)).

## The public demo

Only where `Demo:Enabled` is on: the Azure demo and local development ([ADR 0022](../adr/0022-demo-publica.md)).

- `POST /api/auth/demo {role}` opens a normal session, **without a password**, as one of the demo pharmacy's three users. Their emails use the reserved `.invalid` domain (RFC 2606), and their random passwords are known to nobody.
- Their token carries a `demo` claim. Every visitor shares these users, so the API refuses them anything that would affect the others: user management, editing the pharmacy and changing passwords.
- A demo session ends at the next local midnight at the latest. The next day the visitor goes through the demo login again, which regenerates the data.
- **20 demo logins per minute per IP** (ASP.NET Core rate limiter, 429). The endpoint is anonymous and every call creates a session.

## Secrets

| Secret | Development | Production (Azure, [ADR 0020](../adr/0020-despliegue-en-azure-planes-gratuitos.md)) |
|---|---|---|
| Database password | `.env` (git-ignored) | **None:** the server accepts Microsoft Entra ID only |
| Connection string | user-secrets | No secret: `Authentication=Active Directory Managed Identity` |
| JWT signing key | user-secrets | Key Vault, generated by the pipeline the first time |
| Initial platform admin password | `.env` (local Docker only) | Key Vault; must be changed at first login |
| Azure credentials for GitHub Actions | — | **None:** OIDC federated credential for `main` |

No secret is in the repository.

## Other protections

- **Security headers:** `nosniff`, `X-Frame-Options: DENY` and a strict Content-Security-Policy outside development, plus HSTS in production. The service worker is registered without inline scripts.
- **The redirect after login** accepts internal paths only (no open redirects).
- **Unexpected errors** answer 500 without internal details.
- **Vulnerable packages break the build** (`TreatWarningsAsErrors` with NuGet audit). On the frontend, `npm audit --omit=dev` must be clean. The container image is chiseled (no shell) and runs as a non-root user.
