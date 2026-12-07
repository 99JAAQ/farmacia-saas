# 0022. Demo pública: entrar por rol sin contraseña y datos que se regeneran cada día

- **Estado:** Aceptada
- **Fecha:** 2026-12-07

## Contexto

La demo publicada en Azure ([ADR 0020](0020-despliegue-en-azure-planes-gratuitos.md)) solo mostraba el login, sin datos. Para quien evalúa el proyecto (un reclutador, un entrevistador técnico), eso no muestra nada: tendría que pedir una cuenta, crear una farmacia, productos, una compra y abrir caja antes de ver una venta.

Hay tres requisitos que tiran en sentidos distintos:

- **Entrar en un clic**, sin pedir credenciales a nadie.
- **Ver una farmacia en uso:** ventas del día, alertas, fiados, una factura vencida, una inconsistencia.
- **Que un visitante no arruine la demo de los demás:** todos comparten los mismos usuarios y la misma farmacia.

## Decisión

- **Modo demo apagado por defecto** (`Demo:Enabled`). Solo lo encienden el despliegue de la demo (parámetro `enableDemo` de `infra/main.bicep`) y el ambiente de desarrollo. Con la demo apagada, `GET /api/auth/demo` responde una lista vacía (no un 404, que dejaría un error en la consola del navegador en cada login de una farmacia real), `POST` responde 404 y el login no muestra los botones.
- **Una farmacia de demostración con tres usuarios** (dueño, cajero, bodeguero):
  - Sus correos usan el dominio reservado `demo.invalid` (RFC 2606). Ningún buzón real lo tiene, así que no chocan con usuarios reales, y el dominio basta para reconocerlos, sin una columna nueva.
  - Su contraseña es aleatoria, nadie la conoce y no se guarda en ningún lado.
  - Solo se entra por `POST /api/auth/demo {role}`, que abre una sesión normal: el mismo JWT y el mismo refresh token, más el claim `demo`.
- **Datos generados por el dominio** (`DemoDataGenerator`). La semana se arma con los mismos métodos que usa la app:
  - compras confirmadas con lotes;
  - seis turnos cerrados (uno con faltante) y el de hoy abierto con ventas;
  - fiados y un abono;
  - una factura de proveedor vencida y pagada en parte;
  - una venta sin conexión con un precio viejo, que deja una inconsistencia.

  Por eso el kardex, los cierres, el panel y las alertas cuadran, y las reglas del dominio frenan datos imposibles (lo hicieron dos veces mientras se escribía). La semilla es fija y las fechas se corren al día de la visita.
- **Regenerar en el primer ingreso demo de cada día, no con un temporizador:**
  - La app de la demo se apaga sin visitas (`minReplicas 0`), así que un temporizador nocturno no correría.
  - Al entrar, si la farmacia no tiene un turno abierto hoy, se borran sus datos del negocio (`TenantDataPurge`: las tablas con `PharmacyId`, en orden de dependencias según el modelo de EF) y se genera la semana de nuevo, en una transacción con `sp_getapplock`.
  - El primer visitante del día espera unos segundos; los demás, nada (una consulta).
- **El restablecimiento conserva los contadores y los bloques de números** (`DocumentCounters`, `TicketNumberBlocks`):
  - Un navegador guarda su bloque de números de tiquete ([ADR 0021](0021-vender-sin-conexion.md)). Si el bloque desapareciera, el cajero que vuelve al día siguiente tendría ventas rechazadas.
  - Los tiquetes siguen numerando desde donde iban, como en una farmacia real.
- **Una sesión demo dura hasta la medianoche de Colombia.** El refresh token de un usuario demo vence a más tardar a las 00:00. Al día siguiente el visitante vuelve a pasar por el botón, y así por el restablecimiento. Sin esto, la cookie de ayer abriría la farmacia de ayer.
- **Lo que afecta a otros visitantes no se permite:**
  - cambiar la contraseña (cerraría las sesiones de los demás);
  - administrar usuarios (desactivar al cajero dejaría a todos sin cajero);
  - editar los datos de la farmacia (el nombre sale en los tiquetes de todos).

  Las políticas `ManageUsers` y `ManagePharmacy` exigen que el token no tenga el claim `demo`, y `change-password` responde 403. El frontend esconde esas pantallas (`can()` y el enlace de la barra lateral); quien las hace cumplir es la API. Lo demás (vender, devolver, fiar, comprar, ajustar) se permite: es lo que se quiere mostrar, y al día siguiente vuelve a empezar.
- **Límite de 20 ingresos demo por minuto y por IP** (`RateLimiter` de ASP.NET Core). El endpoint es anónimo y cada llamada crea una sesión; sin límite, cualquiera podría llenar la tabla de refresh tokens.

## Alternativas consideradas

- **Credenciales en el README:** más simple, pero cualquiera podría cambiar la contraseña del dueño y dejar la demo inservible hasta arreglarla a mano.
- **Sin acceso, solo video:** cero riesgo, pero el evaluador no puede tocar nada.
- **Restablecer con un job programado de Container Apps:** nadie espera, pero suma un recurso en Bicep, otra identidad con acceso a la base y otra pieza que mantener.
- **Un botón "Restablecer demo":** un visitante borraría lo que otro está probando en ese momento.
- **Una farmacia por visitante:** aislamiento total, pero llena la base de farmacias abandonadas y necesita limpiarlas; la oferta gratuita de Azure SQL tiene 32 GB.

## Consecuencias

- **A favor:**
  - Un evaluador entra en un clic y ve una farmacia "de hoy" en cualquiera de los tres roles, también la venta sin conexión.
  - La demo se repara sola cada día, haga lo que haga un visitante.
  - El generador sirve también como prueba de integración del dominio completo: `DemoDataTests` verifica que el kardex cuadra, que los tiquetes no tienen huecos y que la limpieza no toca otras farmacias.
- **En contra:**
  - Durante el día, un visitante ve lo que hicieron los anteriores; por ejemplo, alguien puede haber vendido todo el acetaminofén.
  - El primer ingreso del día tarda unos segundos más, y bastante más si además la base gratuita estaba pausada.
  - Los Ids de los productos cambian cada día. Un carrito o una venta en la cola de un navegador del día anterior pueden fallar: la venta queda rechazada y visible en el POS.
  - El claim `demo` es una regla más que recordar: una pantalla nueva que afecte a otros visitantes debe sumarse a las políticas que lo excluyen.
