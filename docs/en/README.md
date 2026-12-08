# Farmacia SaaS: documentation in English

The project's full documentation is in Spanish, in [`docs/`](../README.md), because the team and the pharmacy it was built for work in Spanish. These pages cover in English what a technical reviewer usually wants to read:

| Page | What it covers |
|---|---|
| [Architecture](architecture.md) | Clean Architecture with CQRS, the path of a request, errors as ProblemDetails, cross-cutting decisions |
| [Security](security.md) | JWT and rotating refresh tokens, named policies, tenant isolation in two layers (code and SQL Server Row-Level Security), the public demo |
| [Selling offline](offline-sales.md) | The offline-first point of sale: one local queue for every sale, ticket number blocks per device, idempotent sync, discrepancies instead of rejections |
| [Design decisions](decisions.md) | A summary of the 22 architecture decision records (ADRs), each linked to the full record in Spanish |

The [README](../../README.en.md) has the feature list, the stack, a 2-minute video and how to run it.

## Glossary

The code is in English; the app and the business are in Spanish. A few terms come up everywhere:

| Spanish | English | Meaning here |
|---|---|---|
| Farmacia, droguería | Pharmacy | The tenant (`Pharmacy`, `PharmacyId`) |
| Dueño | Owner | Runs the pharmacy; sees costs and margins |
| Cajero | Cashier | Sells and handles the cash register |
| Bodeguero | Stock keeper | Receives purchases and manages inventory |
| Turno, caja | Shift, cash register | `CashSession`: one open per pharmacy, closed with a blind count |
| Lote | Batch | Stock lives in batches, each with its expiration date and real unit cost |
| Kardex | Stock ledger | `StockMovement`: one row per change to a batch |
| Fiado | Store credit | Selling on credit to trusted customers (`CreditAccount`) |
| Tiquete | Ticket, receipt | The sale's printed receipt, with a gap-free number per pharmacy |
| Inconsistencia | Discrepancy | Something that no longer matched when an offline sale reached the server |
| NIT | Tax id | Colombian tax id with a check digit (`Nit` value object) |
| IVA | VAT | 0 %, 5 % or 19 %; retail prices include it |
