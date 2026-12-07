# 0021. Vender sin conexión: una cola local para toda venta, números por bloques y el mostrador como verdad

- **Estado:** Aceptada
- **Fecha:** 2026-12-07

## Contexto

En la farmacia se va la luz y el internet es inestable. Hasta ahora, cada venta necesitaba al servidor en ese momento, porque él:

- asigna el número del tiquete;
- verifica el stock y elige los lotes (FEFO);
- toma el precio del catálogo.

Sin conexión, el POS no podía vender, y cerrar el mostrador una hora no es una opción. El modelo se preparó para esto desde la fase 1: los Ids son Guid v7 generados en el dominio, y el dominio no depende de la base.

## Decisión

- **Alcance:** sin conexión solo se **vende**, y solo en un turno **ya abierto**, con efectivo, tarjeta (el datáfono tiene su propia conexión), Nequi/Daviplata o transferencia. También se puede imprimir y reimprimir. Abrir o cerrar caja, devoluciones, abonos, compras y **fiado** esperan a que vuelva internet. El fiado necesita que el servidor verifique el cupo en ese momento.
- **Una sola ruta: toda venta pasa por una cola local** (IndexedDB), haya conexión o no. El POS crea la venta en el navegador, con su Id y su número, imprime el tiquete y la deja en la cola. Con internet, la cola se vacía enseguida. Así no hay un camino "en línea" y otro "sin conexión" que mantener y probar por separado. La única excepción es la venta fiada, que sigue por `POST /api/sales`, solo con conexión.
- **Una PWA en el navegador:** la misma app React, instalable, con un service worker. No es un programa aparte.
- **Números por bloques por equipo** (`TicketNumberBlock`):
  - Cada navegador genera un identificador de equipo y, mientras tiene internet, pide bloques de 50 números (`POST /api/sales/number-blocks`).
  - Los bloques salen del mismo contador de la farmacia (`DocumentCounters`, `MERGE … HOLDLOCK` que avanza 50), así que dos equipos nunca tienen el mismo número.
  - El servidor rechaza un número que no pertenezca a un bloque de ese equipo.
  - El tiquete impreso sin conexión ya lleva su número definitivo.
- **Sincronización idempotente:** `PUT /api/sales/{id}`, con el Id que eligió el equipo.
  - La primera vez responde 201; si la venta ya había llegado, 200 con la misma venta.
  - Dos copias simultáneas: la clave primaria frena la segunda con un 409, y su reintento recibe el 200.
- **Lo que pasó en el mostrador es la verdad** (`Sale.RecordFromCounter`). Una venta que ya ocurrió no se rechaza por algo que cambió mientras no había conexión. Se registra tal como fue, y cada diferencia queda como **inconsistencia** (`SaleDiscrepancy`) para que el dueño la revise y la cierre con una nota:

  | Caso | Qué se registra |
  |---|---|
  | Precio cobrado distinto al del catálogo | La venta con el precio cobrado (el cliente ya pagó) |
  | Stock insuficiente (otra caja vendió lo mismo) | Lo que hay por FEFO; el resto sale del lote que vence último, que queda **en negativo** (`Batch.SellBeyondStock`, la única operación que lo permite). Si el producto no tiene ningún lote, el stock no se puede descontar y se avisa |
  | Producto descontinuado | La venta, igual |
  | Turno ya cerrado cuando llega | La venta, con el efectivo que no entró en el conteo |

  Se sigue rechazando lo que no puede ocurrir en un mostrador que funciona bien:
  - pagos que no cuadran;
  - una presentación de otro producto;
  - precio en cero;
  - la fórmula médica sin marcar;
  - el fiado.

## Alternativas consideradas

- **Dos caminos (en línea directo, sin conexión por cola):** es menos código al principio, pero el camino sin conexión, el que se usa poco, sería el que fallaría sin que nadie lo notara.
- **App de escritorio con SQLite (Electron o Tauri):** los datos locales son más robustos, pero es un segundo programa que instalar, actualizar y mantener.
- **Número provisional ("OFF-7") que el servidor reemplaza al sincronizar:** es más simple, pero el cliente se lleva un papel con un número que no existe en el sistema.
- **Rechazar lo que no cuadra y dejarlo en una bandeja de pendientes:** da más control, pero el efectivo del turno y el stock quedan desfasados hasta que alguien actúe, y una venta real podría perderse.
- **Fiado sin conexión con el cupo conocido:** dos cajas podrían pasar el cupo del mismo cliente. Se dejó fuera del alcance.

## Consecuencias

- **Puede haber saltos en la numeración:** los números de un bloque que un equipo no usó, por ejemplo si se cambia el computador, quedan sin tiquete. Son esperados, no ventas perdidas.
- **El stock puede quedar en negativo** después de una sincronización, y el dueño lo ve como inconsistencia. Un conteo físico (`AdjustToCount`) lo corrige.
- **La hora de la venta (`SoldAt`) es la del equipo,** y `ReceivedAt` registra cuándo llegó al servidor. Un reloj mal puesto en el computador de la caja movería la venta de día en el panel.
- **Solo quien abrió el turno puede sincronizar sus ventas:** la sesión del navegador es la de ese cajero.
- **Cerrar la caja con ventas en la cola** se impide en la pantalla (paso 12c). Si aun así una venta llega después del cierre, queda marcada.
