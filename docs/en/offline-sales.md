# Selling offline

> Spanish originals, with more detail: [ADR 0021](../adr/0021-vender-sin-conexion.md) and the offline section of [frontend.md](../frontend.md).

## The problem

The pharmacy loses power and internet often. Until phase 6, every sale needed the server at that moment, because the server:

- assigned the ticket number;
- checked the stock and chose the batches (first to expire, first out);
- took the price from the catalog.

Without a connection the counter could not sell, and closing it for an hour is not an option.

The model had been prepared for this since phase 1. Ids are Guid v7 generated in the domain, so a browser can create a sale's id with no risk of collision, and the domain does not depend on the database.

## What can be done offline

**Only selling, and only in a shift that is already open**, paid in cash, card (the card terminal has its own connection), mobile wallet or bank transfer. Printing and reprinting tickets also work.

Everything else waits for the connection: opening or closing the register, returns, purchases, credit payments and **store credit**. Store credit needs the server to check the customer's limit at that moment; two registers could otherwise exceed it.

## The design

```mermaid
sequenceDiagram
    autonumber
    participant POS as Browser (PWA)
    participant IDB as IndexedDB
    participant API as API
    participant DB as SQL Server

    Note over POS,API: While online, ahead of time
    POS->>API: POST /api/sales/number-blocks { deviceId }
    API->>DB: MERGE … HOLDLOCK: counter += 50
    API-->>POS: { first: 351, last: 400 }
    POS->>IDB: keep the block and the POS catalog

    Note over POS: Charging (with or without internet)
    POS->>IDB: take the next number (in a transaction)
    POS->>POS: build the ticket (same arithmetic as the server)
    POS->>IDB: put the sale in the outbox
    POS->>POS: print

    Note over POS,API: Whenever there is a connection
    POS->>API: PUT /api/sales/{id} (oldest first)
    API->>DB: record the sale as it happened + discrepancies
    API-->>POS: 201 (new) or 200 (already there)
    POS->>IDB: remove it from the outbox
```

### One path for every sale

**Every sale goes through a local queue (an outbox in IndexedDB), online or not.**

1. The point of sale creates the sale in the browser, with its id and its number.
2. It prints the ticket and leaves the sale in the queue.
3. With internet, the queue empties at once.

There is no "online path" and "offline path" to build and test separately. A separate offline path would be the one used least, and so the one that breaks without anyone noticing. The only exception is a sale on store credit, which goes straight to `POST /api/sales` and needs a connection.

The sender sends the queue:

- at startup, with every new sale, when the connection returns and every 30 seconds;
- oldest sale first, stopping at the first one that must be retried (network error, 401, 409, 5xx);
- one browser tab at a time (Web Locks); the other tabs hear about it through `BroadcastChannel`.

A sale the server refuses by a rule (400, 403, 404) is marked as rejected and is not retried.

### A PWA, not a second program

It is the same React app, installable, with a service worker (`vite-plugin-pwa`, Workbox). The service worker:

- caches the app's files, never the API's responses;
- opens the app after a reload with no connection.

The browser keeps a copy of three things:

- the POS catalog (`GET /api/products/pos-catalog`: active products and prices, no stock or costs);
- the cashier's open shift;
- the pharmacy's header for the ticket.

The access token is never stored. Offline, the session runs in an `offline` state with the device's last user. When the connection returns, the real session is recovered from the refresh cookie and the queue is sent.

A new version of the app is applied on the next screen change, never by reloading in the middle of a sale.

### Ticket numbers: blocks per device

A printed ticket must carry a number that never repeats. A provisional "OFF-7" that the server later replaces would leave the customer holding a number that does not exist in the system. So:

- Each browser generates a device id and, while online, asks for **blocks of 50 numbers**. A block comes from the pharmacy's same counter, which advances by 50 in one `MERGE … HOLDLOCK` statement, so two devices never get the same number.
- A number is taken inside an IndexedDB transaction, so two tabs cannot take the same one. A new block is requested when fewer than 25 numbers are left.
- The server **rejects a number that does not belong to one of that device's blocks**.
- With no numbers left and no connection, the point of sale does not charge.

The trade-off: numbers a device never used, for example when a computer is replaced, leave gaps. Those gaps are expected, not lost sales.

### Idempotent sync

`PUT /api/sales/{id}`, with the id the device chose:

- **201** the first time;
- **200** with the same sale if it had already arrived, for example when the response was lost and the browser retried;
- two simultaneous copies: the primary key stops the second with a **409**, and its retry gets the 200.

A retry never duplicates a sale.

### What happened at the counter is the truth

A sale that already happened, with the customer gone and the money in the drawer, is not rejected because something changed while the register was offline. `Sale.RecordFromCounter` records it **as it happened**, and each difference becomes a **discrepancy** (`SaleDiscrepancy`) for the owner to review and close with a note:

| Case | What is recorded |
|---|---|
| The price charged differs from the catalog | The sale at the price charged (the customer already paid) |
| Not enough stock (another register sold the same units) | What there is, by FEFO; the rest comes out of the batch that expires last, which goes **negative** (`Batch.SellBeyondStock`, the only operation allowed to do that) |
| Discontinued product | The sale, anyway |
| The shift was already closed when it arrived | The sale, with the cash that missed the count |

Whatever cannot happen at a working counter is still rejected:

- payments that do not add up;
- a presentation of another product;
- a zero price;
- a prescription not checked;
- store credit.

Online, stock never goes negative. That is why the `Batches` table has no `CHECK (Quantity >= 0)`: the rule lives in the domain, which allows the one exception. A physical count (`AdjustToCount`) fixes a negative batch.

## What the cashier sees

- **A banner** saying there is no internet, what still works and how many sales are waiting.
- **The shift's sales**, with the queued ones first: "pending" or "the server did not accept it". They can be reprinted from the browser's copy.
- **The shift cannot be closed** while this device has unsent sales.
- **Signing out with unsent sales** asks for confirmation, because only that cashier can send them.

## How it is tested

- **Domain:**
  - every row of the discrepancy table;
  - the negative batch;
  - the rules that still reject.
- **API:**
  - 201/200 idempotency;
  - a number outside the device's blocks;
  - only the cashier who opened the shift;
  - a sale arriving after the shift closed;
  - two simultaneous copies.
- **Integration:** 5 blocks and 10 single numbers requested at the same time, with no repeats and no gaps.
- **Frontend (Vitest):** the queue sender with an injected store:
  - oldest first;
  - only the signed-in user's sales;
  - stop on a network error;
  - mark rule rejections.
- **End to end (Playwright, `e2e/tests/offline.spec.ts`), against the production containers:**
  1. Sell the last box online.
  2. Cut the network and reload the page.
  3. Sell again: the ticket number is the next one in the block.
  4. Restore the network: the sale arrives by itself.
  5. The owner reviews the stock-shortage discrepancy.

Mutations caught:

- a server without idempotency;
- a server that does not check the block;
- a counter that advances by one;
- a sender that does not sort or does not filter by user;
- a sender that keeps going after a network error;
- the e2e test with the sender turned off.
