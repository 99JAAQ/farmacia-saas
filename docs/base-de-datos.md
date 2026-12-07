# Base de datos

SQL Server 2022. En desarrollo corre en Docker en el puerto **14330** (no en el 1433, para no chocar con un SQL Server instalado en la máquina). El esquema lo define EF Core con Fluent API (`Infrastructure/Persistence/Configurations`) y se versiona con migraciones.

## Diagrama entidad-relación

Para que se lea mejor, se omite `PharmacyId`: **todas** las tablas del negocio lo tienen, con una FK a `Pharmacies` sin borrado en cascada. Se omiten también las tablas internas de Identity (`AspNetRoles`, `AspNetUserRoles`, claims y logins).

```mermaid
erDiagram
    Pharmacies ||--o{ AspNetUsers : "tiene usuarios"
    Pharmacies ||--o{ Products : ""
    Categories |o--o{ Products : "clasifica"
    Products ||--|{ SaleUnits : "se vende en"
    Products ||--o{ Batches : "tiene lotes"
    Batches ||--o{ StockMovements : "kardex"
    Suppliers ||--o{ Purchases : "factura"
    Purchases ||--|{ PurchaseItems : "líneas"
    Purchases ||--o{ SupplierPayments : "pagos (a crédito)"
    PurchaseItems |o--o| Batches : "crea al confirmar"
    AspNetUsers ||--o{ RefreshTokens : "sesiones"
    AspNetUsers ||--o{ CashSessions : "abre / cierra"
    CashSessions ||--o{ CashMovements : "movimientos"
    CashSessions ||--o{ Sales : "ventas del turno"
    Sales ||--|{ SaleItems : "líneas"
    Sales ||--|{ Payments : "pagos"
    SaleItems ||--|{ SaleItemBatches : "salió de"
    Batches ||--o{ SaleItemBatches : ""
    Customers ||--o{ Sales : "compras (fiado)"
    Customers ||--o| CreditAccounts : "cuenta de fiado"
    CreditAccounts ||--o{ CreditEntries : "movimientos"
    CreditAccounts ||--o{ CreditPayments : "abonos"
    CashSessions ||--o{ CreditPayments : "abonos del turno"
    Sales ||--o{ SaleReturns : "devoluciones"
    CashSessions ||--o{ SaleReturns : "reintegros del turno"
    SaleReturns ||--|{ SaleReturnItems : "líneas"
    SaleItems ||--o{ SaleReturnItems : "se devuelve en"
    SaleReturnItems ||--o{ SaleReturnItemBatches : "volvió a"
    Batches ||--o{ SaleReturnItemBatches : ""
    Pharmacies ||--o{ DocumentCounters : "últimos números"

    Pharmacies {
        guid Id PK
        string Name
        string TaxId UK "NIT con DV"
        bool IsVatResponsible
    }
    AspNetUsers {
        guid Id PK
        guid PharmacyId FK
        string Email
        string FullName
    }
    Categories {
        guid Id PK
        string Name UK "único por farmacia"
    }
    Products {
        guid Id PK
        guid CategoryId FK "opcional"
        string Name
        string ActiveIngredient
        string BaseUnitName "p. ej. Tableta"
        bool RequiresPrescription
        int VatRate "0, 5 o 19 (IVA incluido en el precio)"
        bool IsActive "inactivo = descontinuado; no se borra"
    }
    SaleUnits {
        guid Id PK
        guid ProductId FK
        string Name "Caja x30"
        int ConversionFactor "unidades base"
        decimal Price
        string Barcode UK "único por farmacia, opcional"
    }
    Batches {
        guid Id PK
        guid ProductId FK
        string LotNumber
        date ExpirationDate
        int Quantity "en unidades base"
        decimal UnitCost "por unidad base, 4 decimales"
        rowversion RowVersion
    }
    StockMovements {
        guid Id PK
        guid BatchId FK
        guid ProductId FK
        int Type "1 compra, 2 venta, 3 ajuste, 4 baja, 5 devolución"
        int QuantityChange "+ entra / - sale"
        int BalanceAfter
        guid ReferenceId "compra, venta o devolución de origen"
        guid PerformedBy FK "quién lo causó (nulo en los antiguos)"
        string Notes "motivo de un ajuste"
    }
    Suppliers {
        guid Id PK
        string Name
        string TaxId UK "NIT, único por farmacia"
    }
    Purchases {
        guid Id PK
        guid SupplierId FK
        string InvoiceNumber UK "único por proveedor"
        date InvoiceDate
        int Status "1 borrador, 2 confirmada"
        int PaymentTerm "1 contado, 2 crédito"
        date DueDate "vencimiento si es a crédito"
        decimal InvoiceDiscount
        decimal AmountPaid "lo pagado; cada pago la actualiza"
        rowversion RowVersion
    }
    SupplierPayments {
        guid Id PK
        guid PurchaseId FK
        decimal Amount
        int Method "1 transferencia, 2 efectivo (caja fuerte), 3 cheque"
        string Reference "número de transferencia o cheque"
        datetimeoffset PaidAt
        guid PaidBy FK
    }
    PurchaseItems {
        guid Id PK
        guid PurchaseId FK
        guid ProductId FK
        guid SaleUnitId FK
        guid BatchId FK "al confirmar"
        int Quantity
        int BonusQuantity
        decimal UnitCost
        int VatRate "0, 5 o 19"
        decimal UnitCostPerBaseUnit "al confirmar"
    }
    Customers {
        guid Id PK
        int DocumentType "códigos DIAN"
        string DocumentNumber UK "único por tipo"
        string FullName
    }
    RefreshTokens {
        guid Id PK
        guid UserId FK
        string TokenHash UK "SHA-256, nunca el token"
        guid FamilyId "un login"
        datetimeoffset ExpiresAt
    }
    CashSessions {
        guid Id PK
        guid OpenedBy FK
        guid ClosedBy FK
        int Status "1 abierto, 2 cerrado"
        decimal OpeningFloat
        decimal ExpectedCash "al cerrar"
        decimal CountedCash "al cerrar"
        rowversion RowVersion
    }
    Sales {
        guid Id PK
        bigint Number UK "tiquete, único por farmacia"
        guid CashSessionId FK
        guid CustomerId FK "si tiene cliente (siempre si fía)"
        guid SoldBy FK
        datetimeoffset SoldAt
        guid PrescriptionCheckedBy FK "si llevaba fórmula"
    }
    SaleItems {
        guid Id PK
        guid SaleId FK
        guid ProductId FK
        guid SaleUnitId FK
        int Quantity
        decimal UnitPrice "copia, IVA incluido"
        int VatRate "copia"
        int ConversionFactor "copia"
        bool RequiresPrescription "copia"
    }
    SaleItemBatches {
        guid Id PK
        guid SaleItemId FK
        guid BatchId FK
        int Quantity "unidades base"
        decimal UnitCost "costo del lote"
    }
    Payments {
        guid Id PK
        guid SaleId FK
        int Method "1 efectivo, 2 tarjeta, 3 billetera, 4 transferencia"
        decimal Amount "aplicado a la venta"
        decimal Received "efectivo entregado"
    }
    SaleReturns {
        guid Id PK
        bigint Number "consecutivo propio"
        guid SaleId FK
        guid CashSessionId FK "turno del reintegro"
        guid ReturnedBy FK
        datetimeoffset ReturnedAt
        string Reason
        decimal CreditedToAccount "descontado de la deuda; el resto fue en efectivo"
    }
    SaleReturnItems {
        guid Id PK
        guid SaleReturnId FK
        guid SaleItemId FK
        int Quantity "en la presentación vendida"
        decimal UnitPrice "copia del tiquete"
        int Disposition "1 reingresa, 2 se descarta"
    }
    SaleReturnItemBatches {
        guid Id PK
        guid SaleReturnItemId FK
        guid BatchId FK
        int Quantity "unidades base"
        decimal UnitCost "costo del lote"
    }
    CreditAccounts {
        guid Id PK
        guid CustomerId FK "una cuenta por cliente"
        decimal Limit "cupo"
        decimal Balance "deuda actual"
        datetimeoffset DebtSince "debe desde"
        bool IsSuspended
        rowversion RowVersion
    }
    CreditEntries {
        guid Id PK
        guid CreditAccountId FK
        int Type "1 fiado, 2 abono, 3 devolución"
        decimal Change "+ sube la deuda, − la baja"
        decimal BalanceAfter
        guid ReferenceId "venta, abono o devolución"
    }
    CreditPayments {
        guid Id PK
        bigint Number "consecutivo propio"
        guid CreditAccountId FK
        guid CashSessionId FK
        int Method "nunca fiado"
        decimal Amount
        decimal BalanceAfter
    }
    DocumentCounters {
        guid PharmacyId PK
        int Document PK "1 tiquete, 2 devolución, 3 abono"
        bigint LastNumber
    }
    CashMovements {
        guid Id PK
        guid CashSessionId FK
        guid RegisteredBy FK
        int Type "1 ingreso, 2 egreso"
        decimal Amount "siempre positivo"
        string Reason
    }
```

`Customers` se relaciona con las ventas (cliente opcional, obligatorio si se fía). Un cliente puede tener una cuenta de fiado (`CreditAccounts`), con sus movimientos (`CreditEntries`) y sus abonos (`CreditPayments`).

## Convenciones del esquema

| Convención | Por qué |
|---|---|
| **Ids `uniqueidentifier`** (Guid v7) generados por la aplicación (`ValueGeneratedNever`) | El POS offline crea registros sin conexión. Contra: SQL Server ordena los Guid por sus últimos bytes y el índice clustered se fragmenta; a escala de una farmacia no importa (ver [ADR 0002](adr/0002-ids-guid-v7-en-el-dominio.md)). |
| **`PharmacyId` en toda tabla del negocio**, FK sin cascada | Aislamiento por farmacia. Borrar una farmacia nunca borra en cascada sus datos por accidente. |
| **Hijos de un agregado con borrado en cascada** (`PurchaseItems`, `CashMovements`, `SaleUnits`) | Viven y mueren con su raíz. Entre agregados distintos no hay cascada. |
| **Enums como `int`** en la base (y como texto en el JSON de la API) | El valor numérico es estable; en la API el texto es legible. Los significados están en la tabla de abajo. |
| **Dinero `decimal(18,2)`; costos por unidad `decimal(18,4)`** | Una caja de $10.000 con 30 tabletas cuesta 333,3333 cada una; con 2 decimales se acumularía el error de redondeo. |
| **Fechas y horas `datetimeoffset`** con la hora de Colombia (-05:00); **fechas sin hora `date`** | El offset deja claro a qué hora local ocurrió algo. Un vencimiento es un día, no un instante. |
| **`RowVersion`** en `Batches`, `Purchases` (también los pagos a proveedores), `CashSessions` y `CreditAccounts` | Concurrencia optimista: dos cambios simultáneos sobre la misma fila no se pisan (la API responde 409). |
| **Sin `CHECK (Quantity >= 0)` en `Batches`** | A propósito: la sincronización offline (fase 6) puede dejar stock negativo, y se marca para revisar. La regla "nunca negativo en línea" vive en el dominio. |
| **NIT guardado como texto** (`900123456-8`) | `NitConverter` convierte el value object `Nit` a texto y viceversa. |

## Índices con una regla de negocio

| Índice | Garantiza |
|---|---|
| `Pharmacies (TaxId)` único | Una farmacia por NIT. |
| `Suppliers (PharmacyId, TaxId)` único | No hay proveedores duplicados en una farmacia. |
| `Purchases (PharmacyId, SupplierId, InvoiceNumber)` único | La misma factura no se digita dos veces. El número se guarda en mayúsculas: "fe-12" y "FE-12" son la misma. |
| `SaleUnits (PharmacyId, Barcode)` único, **filtrado** `WHERE Barcode IS NOT NULL` | Un código de barras identifica una sola presentación; muchas presentaciones pueden no tener código. |
| `SaleUnits (ProductId, Name)` único | Un producto no tiene dos presentaciones con el mismo nombre. |
| `Customers (PharmacyId, DocumentType, DocumentNumber)` único | Un cliente por documento. |
| `CashSessions (PharmacyId)` único, **filtrado** `WHERE Status = 1`, llamado `IX_CashSessions_OneOpenPerPharmacy` | **Un solo turno abierto por farmacia** (una caja). Los cerrados no cuentan. `UnitOfWork` lo reconoce por su nombre para dar un mensaje claro. |
| `Sales (PharmacyId, Number)` único | Un número de tiquete por venta. Los números los asigna `DocumentCounters`; el índice es la última defensa. |
| `SaleReturns (PharmacyId, Number)` único | Igual, para las devoluciones (su propio consecutivo). |
| `CreditPayments (PharmacyId, Number)` único | Igual, para los abonos. |
| `CreditAccounts (PharmacyId, CustomerId)` único | Una cuenta de fiado por cliente. |
| `RefreshTokens (TokenHash)` único | Búsqueda directa del token presentado. |

Los demás índices aceleran consultas frecuentes: lotes de un producto por vencimiento (FEFO), kardex por lote o producto y fecha, compras por estado y fecha.

## Valores de los enums

| Columna | Valores |
|---|---|
| `StockMovements.Type` | 1 = Compra, 2 = Venta, 3 = Ajuste por conteo, 4 = Baja por vencimiento, 5 = Devolución de cliente |
| `Purchases.Status` | 1 = Borrador, 2 = Confirmada |
| `Purchases.PaymentTerm` | 1 = Contado, 2 = Crédito |
| `PurchaseItems.VatRate` | 0 = Excluido/exento, 5 = 5 %, 19 = 19 % (el valor es el porcentaje) |
| `Customers.DocumentType` | Códigos DIAN: 12 = TI, 13 = CC, 22 = CE, 31 = NIT, 41 = Pasaporte, 47 = PEP, 48 = PPT |
| `CashSessions.Status` | 1 = Abierto, 2 = Cerrado |
| `CashMovements.Type` | 1 = Ingreso, 2 = Egreso |
| `Payments.Method` | 1 = Efectivo, 2 = Tarjeta, 3 = Billetera (Nequi/Daviplata), 4 = Transferencia, 5 = Fiado |
| `Products.VatRate`, `SaleItems.VatRate` | Igual que `PurchaseItems.VatRate`: el valor es el porcentaje |
| `SaleReturnItems.Disposition` | 1 = Vuelve al inventario, 2 = Se descarta |
| `SupplierPayments.Method` | 1 = Transferencia, 2 = Efectivo (de la caja fuerte), 3 = Cheque |
| `DocumentCounters.Document` | 1 = Tiquete de venta, 2 = Devolución, 3 = Abono |
| `SaleDiscrepancies.Type` | 1 = Precio distinto, 2 = Stock insuficiente, 3 = Producto descontinuado, 4 = Turno ya cerrado |
| `CreditEntries.Type` | 1 = Fiado (venta), 2 = Abono, 3 = Devolución de algo fiado |

## Los consecutivos (tiquetes y devoluciones)

`DocumentCounters` guarda el último número usado por cada farmacia **y tipo de documento** (tiquete, devolución; el fiado y los abonos serán valores nuevos del enum `NumberedDocument`). `DocumentNumberSequence` lo incrementa con **una sola sentencia** (`MERGE … WITH (HOLDLOCK) … OUTPUT`), dentro de la misma transacción que guarda el documento:

- **Leer el número y guardarlo en dos pasos no sirve:** dos cajas leerían el mismo número. Un test lo comprueba: con esa versión ingenua, las ventas simultáneas repiten número.
- **`HOLDLOCK` mantiene la fila bloqueada hasta el commit.** Una venta simultánea **espera** unos milisegundos en vez de fallar.
- **Si la venta falla** (stock, pagos), la transacción se deshace y el número no se consume: los tiquetes no tienen saltos.
- **El bloqueo también ordena las devoluciones.** `RegisterSaleReturn` reserva su número **antes** de leer las devoluciones anteriores del tiquete: una devolución simultánea espera y, al seguir, ya ve la primera. Así dos cajas nunca devuelven entre las dos más de lo vendido. Un test lo comprueba, y falla si se lee antes de reservar.

En la fase 6, el contador podrá entregar rangos de números por equipo para vender sin conexión.

## Row-Level Security (aislamiento entre farmacias)

Además del filtro por `PharmacyId` que pone cada repositorio, SQL Server aplica una política de Row-Level Security ([ADR 0014](adr/0014-row-level-security.md)):

| Pieza | Qué hace |
|---|---|
| `tenancy.fn_TenantAccess(@PharmacyId)` | Deja pasar la fila si es de la farmacia de la sesión (`SESSION_CONTEXT(N'PharmacyId')`) o si la sesión salta el aislamiento (`SESSION_CONTEXT(N'TenantBypass') = 1`) |
| `tenancy.PharmacyIsolation` | Aplica la función a las 23 tablas con `PharmacyId` y a `Pharmacies` (por su `Id`): `FILTER` (lo que se ve), `BLOCK AFTER INSERT` y `BLOCK AFTER UPDATE` (no se escribe ni se mueve una fila a otra farmacia) |
| `TenantSessionInterceptor` (Infrastructure) | Al abrir cada conexión fija las dos claves, de solo lectura: la farmacia del token (o `NULL` sin token) y el bypass (0, o 1 solo en el seeder y en los tests) |

Fuera de la política: las tablas de Identity (también `AspNetUsers`, porque el login busca al usuario antes de saber su farmacia), `RefreshTokens` y `__EFMigrationsHistory`.

**Para consultar la base a mano** (Azure Data Studio, sqlcmd), sin contexto se ven 0 filas de negocio. Para verlas todas en esa conexión:

```sql
EXEC sp_set_session_context N'TenantBypass', 1;
```

## Las tablas de Identity

ASP.NET Core Identity vive en el mismo `FarmaciaDbContext`. Así, por ejemplo, una farmacia y su dueño se pueden crear en la misma transacción.

- `AspNetUsers` tiene cuatro columnas propias:
  - `PharmacyId`: cada usuario pertenece a una sola farmacia; es nulo solo para el administrador de la plataforma.
  - `FullName`.
  - `IsActive`: un usuario desactivado no entra, y nunca se borra.
  - `MustChangePassword`: tiene una contraseña temporal.

  El `UserName` es el email.
- `AspNetRoles` tiene cuatro roles: `Owner`, `Cashier`, `StockKeeper` y `PlatformAdmin`.
- `AspNetUserRoles` relaciona usuarios y roles.
- Las demás (`AspNetUserClaims`, `AspNetUserLogins`, `AspNetUserTokens`, `AspNetRoleClaims`) las crea Identity y hoy no se usan.

## Migraciones

Están en `src/Farmacia.Infrastructure/Persistence/Migrations`, en orden:

| Migración | Agrega |
|---|---|
| `InitialCreate` | Farmacias, catálogo, proveedores, clientes, lotes y kardex |
| `AddIdentity` | Usuarios y roles |
| `AddRefreshTokens` | Sesiones (refresh tokens) |
| `AddPharmacyVatResponsibility` | `Pharmacies.IsVatResponsible` (editada a mano: `defaultValue: true`) |
| `AddPurchases` | Compras y sus líneas |
| `AddCashSessions` | Turnos de caja y movimientos |
| `AddSales` | Ventas, líneas, lotes de cada línea, pagos, contador de tiquetes y `Products.VatRate` |
| `AddSaleReturns` | Devoluciones con sus líneas y lotes; `SaleCounters` pasa a `DocumentCounters` (editada a mano: copia los números de tiquete antes de borrar la tabla vieja, y al revés en `Down`) |
| `AddCustomerAndCreditToSales` | `Sales.CustomerId` (el cliente de una venta fiada) y `SaleReturns.CreditedToAccount` (lo que una devolución descontó de la deuda) |
| `AddCreditAccounts` | Cuentas de fiado, sus movimientos y los abonos |
| `AddProductIsActive` | `Products.IsActive` (editada a mano: `defaultValue: true`, para no desactivar los productos existentes) |
| `AddStockMovementPerformedBy` | `StockMovements.PerformedBy`: quién causó cada movimiento del kardex (admite nulos para los anteriores) |
| `AddSupplierPayments` | Pagos a proveedores por factura y `Purchases.AmountPaid` (0 en las compras existentes) |
| `AddRowLevelSecurity` | Esquema `tenancy`, la función `fn_TenantAccess` y la política `PharmacyIsolation` sobre las tablas con `PharmacyId` y `Pharmacies` (escrita a mano: el modelo de EF no cambia; ver abajo) |
| `AllowUsersWithoutPharmacy` | `AspNetUsers.PharmacyId` admite nulos, para el administrador de la plataforma (editada a mano: `Down` se detiene si hay usuarios sin farmacia, en vez de asignarles `Guid.Empty`) |
| `AddUserStatus` | `AspNetUsers.IsActive` y `MustChangePassword` (editada a mano: `IsActive` con `defaultValue: true`, para no desactivar a los usuarios existentes) |
| `AddProductMinimumStock` | `Products.MinimumStock` (opcional, en unidades base): por debajo, el producto aparece en las alertas |
| `AddCounterSales` | `Sales.DeviceId` y `ReceivedAt` (ventas que llegan de la cola del POS), `TicketNumberBlocks` (bloques de números por equipo) y `SaleDiscrepancies` (inconsistencias para el dueño). Editada a mano: las dos tablas nuevas entran a la política de Row-Level Security |

Comandos (desde la raíz del repo):

```bash
# Crear una migración después de cambiar el modelo o una configuración
dotnet ef migrations add NombreEnPascalCase --project src/Farmacia.Infrastructure --startup-project src/Farmacia.Api --output-dir Persistence/Migrations

# Aplicarla a la base de desarrollo
dotnet ef database update --project src/Farmacia.Infrastructure --startup-project src/Farmacia.Api

# Deshacer la última migración si todavía no se aplicó ni se subió
dotnet ef migrations remove --project src/Farmacia.Infrastructure --startup-project src/Farmacia.Api
```

Reglas:

- **Revise siempre el `Up()` generado** antes de aplicarlo: nombres de tablas, tipos, índices, filtros.
- **Una migración ya subida al repositorio no se modifica.** Si hay un error, se corrige con una migración nueva.
- **Si EF responde `PendingModelChangesWarning`**, cambió el modelo y falta crear la migración.
- **Detenga la API antes de crear una migración.** Si está corriendo, bloquea los archivos que hay que compilar.
- **Los tests aplican las migraciones reales** a un SQL Server desechable. Si una migración está mal, los tests de integración lo detectan.
- **Una tabla nueva con `PharmacyId` debe entrar en la política de RLS** en su misma migración: `migrationBuilder.AddTenantIsolation("Tabla")` en `Up()` y `RemoveTenantIsolation("Tabla")` en `Down()`, antes de borrarla. `RowLevelSecurityTests` falla si se olvida.
- **Una migración que modifique datos** (no solo el esquema) no ve ninguna fila de las tablas con RLS, salvo que primero ejecute `EXEC sp_set_session_context N'TenantBypass', 1;` en el mismo bloque de SQL.

## Cómo conectarse a la base de desarrollo

Con Azure Data Studio, SSMS o la extensión SQL Server de VS Code:

- Servidor: `localhost,14330`
- Autenticación: SQL Server, usuario `sa`, con la contraseña de su `.env`
- Base de datos: `Farmacia`
- Marque "Trust server certificate" (el certificado de desarrollo es autofirmado).
