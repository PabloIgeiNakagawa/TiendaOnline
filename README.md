# TechStore — E-commerce + Tesorería

Tienda online de componentes de PC y backoffice financiero en un mismo repositorio. La tienda cubre catálogo, carrito, checkout con MercadoPago o transferencia, gestión de pedidos, reparto con seguimiento en vivo y panel de administración. **Tesorería** es una segunda aplicación (solución y deploy propios) con ledger de doble entrada, conciliación bancaria y front Angular.

[![CI TiendaOnline](https://github.com/PabloIgeiNakagawa/TiendaOnline/actions/workflows/dotnet-tests.yml/badge.svg)](https://github.com/PabloIgeiNakagawa/TiendaOnline/actions/workflows/dotnet-tests.yml)
[![CI + Deploy TiendaOnline](https://github.com/PabloIgeiNakagawa/TiendaOnline/actions/workflows/publish.yml/badge.svg)](https://github.com/PabloIgeiNakagawa/TiendaOnline/actions/workflows/publish.yml)
[![CI + Deploy Tesorería](https://github.com/PabloIgeiNakagawa/TiendaOnline/actions/workflows/publish-tesoreria.yml/badge.svg)](https://github.com/PabloIgeiNakagawa/TiendaOnline/actions/workflows/publish-tesoreria.yml)

---

## Demo en vivo

| Aplicación | URL |
| :--- | :--- |
| **Tienda** | [techstoreargentina.runasp.net](https://techstoreargentina.runasp.net) |
| **Tesorería** | [tesoreria.runasp.net](https://tesoreria.runasp.net) — se entra desde la tienda con el usuario admin (menú **Tesorería**, SSO) |
| **Health check** | [techstoreargentina.runasp.net/health](https://techstoreargentina.runasp.net/health) |

Hosting en MonsterASP.NET con deploy automático vía GitHub Actions.

### Cuentas de prueba

| Rol | Email | Password |
| :--- | :--- | :--- |
| **Administrador** | admin@gmail.com | 1234 |
| **Repartidor** | repartidor@gmail.com | 1234 |
| **Cliente** | usuario@gmail.com | 1234 |

> En Tesorería no hay usuarios locales: el administrador de la tienda entra por `/admin/tesoreria` con un link SSO firmado. El 2FA (TOTP + códigos de recuperación) se activa por usuario desde el panel de administración.

---

## Stack tecnológico

* **Backend:** ASP.NET Core 10 (LTS) con C# y Clean Architecture.
* **Base de datos:** SQL Server + Entity Framework Core 10 (Code First; migraciones aplicadas y plan de cuentas sembrado en el boot).
* **Frontend tienda:** Razor Views + Bootstrap 5.3.3 + JavaScript. Tema claro/oscuro persistente y diseño responsive (mobile, tablet, escritorio).
* **Backoffice Tesorería:** Angular 22 + Angular Material, servido por `Tesoreria.Web`.
* **Jobs en segundo plano:** Hangfire (SQL Server) — emails transaccionales, vencimiento de pedidos, purga de auditoría y publicación del outbox hacia Tesorería.
* **Testing:** xUnit + Moq + SQLite in-memory (535 tests unitarios y de integración) · Playwright/Chromium (5 smoke E2E) · 123 tests propios de Tesorería.
* **Integraciones:** MercadoPago (checkout + webhooks firmados), Google OAuth (login), Cloudinary (imágenes y comprobantes), Resend (emails).

---

## Funcionalidades

### Tienda online

* **Catálogo:** búsqueda en vivo con sugerencias, filtros por categoría jerárquica y rango de precio, ordenamiento, vista grilla/lista y paginación. En móvil los filtros se abren en un bottom sheet y las selecciones activas se muestran como pills removibles.
* **Ofertas:** precio efectivo calculado con la mejor oferta vigente por producto.
* **Ficha de producto:** galería de imágenes adicionales, ficha técnica por categoría (campos ordenables definidos en el admin) y stock en tiempo real.
* **Favoritos:** corazón en catálogo y ficha, página propia y badge en el header (solo usuarios logueados).
* **Carrito:** persistido en base de datos para usuarios logueados (sesión para anónimos) y fusionado al iniciar sesión; valida stock y refresca precios en cada lectura.
* **Checkout en una página:** retiro local o envío a domicilio con tarifa por provincia (`ZonasEnvio`, re-cotizada en el servidor) y pago por **MercadoPago** (preferencia con envío incluido, webhook firmado, retorno de pago) o **transferencia con comprobante** (JPG/PNG/PDF, aprobación manual del admin). El stock se reserva al confirmar el pago y los pedidos sin pagar vencen a las 24 h.
* **Cuenta:** registro con términos y condiciones, login con password o Google, recuperación y cambio de contraseña por email, perfil y direcciones.
* **Mis pedidos:** filtros por estado, timeline por hitos (realizado → en preparación → enviado → entregado, o cancelado), número de seguimiento y cancelación self-service de pedidos `Nuevo`.
* **Seguimiento en vivo:** el repartidor comparte su GPS y el cliente ve la posición en un mapa Leaflet/OpenStreetMap mientras el pedido está en camino; "sin señal" si la última posición tiene más de 2 minutos.
* **Contenido y SEO:** home con carrusel, WhatsApp flotante, FAQ, contacto, páginas legales, `sitemap.xml` y `robots.txt`.

### Reparto

* Cola de entregas del rol **Repartidor**: pendientes (`Enviado`, primero los más viejos), entregados del día y resumen diario.
* Tomar/liberar pedidos, asignación o reasignación desde el admin y entrega con email al cliente.
* Atajos de "Cómo llegar" (Google Maps, sin origen → GPS del teléfono) y WhatsApp del cliente en envíos a domicilio.

### Administración

* **Panel y reportes:** resumen con timeline de actividad, gráficos de ventas, top productos y clientes, stock inmovilizado y tiempos de preparación. Export CSV por reporte o **ZIP con los 9 reportes**, impresión del dashboard a PDF y cache de 60 s.
* **Pedidos:** listado con filtros y export CSV (los mismos filtros), acciones según estado (enviar, entregar, cancelar con confirmación de reembolso), asignación de repartidor, aprobación/rechazo de transferencias con comprobante, devoluciones de stock y historial de cambios.
* **Productos y catálogo:** alta/edición con imágenes en Cloudinary, galería, ficha técnica y baja lógica; categorías jerárquicas (con guard de bucles), ofertas, campos de ficha técnica por categoría y tarifas de envío por provincia.
* **Usuarios:** alta/edición, roles, activación y configuración de 2FA.
* **Stock:** historial de movimientos (venta, devolución, entrada, ajuste manual, cancelación) con trazabilidad por pedido.
* **Auditoría:** registro automático de cambios con usuario, IP, agente, traza y origen; filtros por entidad, diff legible con toggle a JSON crudo, export CSV y retención de 24 meses con purga mensual.
* **Configuración:** apariencia, contacto, SEO y pagos desde la tabla `AppSettings`; dashboard de Hangfire (`/hangfire`, solo Administrador).

### Tesorería (segunda app)

* **Ledger de doble entrada:** asientos inmutables con invariantes de dominio (≥ 2 líneas, un solo lado por línea, Debe = Haber, importes a 2 decimales), plan de cuentas propio y reembolsos como contra-asiento con el desglose del pago original.
* **Ingesta por eventos:** `pago.aprobado` y `pago.reembolsado` viajan desde un **outbox transaccional** de la tienda; la ingesta es idempotente por `EventoId` y por estado económico (un pedido no se cobra ni se reembolsa dos veces) y el publicador reintenta con backoff y descarta rechazos permanentes.
* **Conciliación:** importación CSV de liquidaciones MercadoPago y extractos bancarios (idempotente por hash SHA-256, parser tolerante con errores por línea), matching por referencia o monto ± 10 días, estados `Pendiente`/`Conciliado`/`ConDiferencia`/`Ambiguo` y cuenta de ajuste sugerida (comisiones MP o diferencias). Arqueo de caja contra el saldo al cierre del día. La conciliación **no mueve el ledger**.
* **Backoffice Angular 22 + Material:** Panel, Libro mayor (con detalle debe = haber), Conciliación y Balance de sumas y saldos; importes y fechas en formato es-AR.
* **Seguridad:** SSO desde la tienda con token HMAC de vida corta + cookie `HttpOnly`/`SameSite=Strict`, API de máquina con `X-Api-Key` fail-closed, y `/health` anónimo con `SELECT 1`.

---

## Arquitectura

```mermaid
flowchart LR
    subgraph TiendaOnline
        Web[Web · MVC Razor] --> App[Application]
        Infra[Infrastructure · EF Core] --> App
        App --> Domain[Domain]
        Web --> Infra
    end
    subgraph Tesoreria
        TWeb[Web · API + Angular] --> TApp[Application]
        TInfra[Infrastructure · EF Core] --> TApp
        TApp --> TDomain[Domain]
        TWeb --> TInfra
    end
    TiendaOnline -- "eventos (outbox + X-Api-Key)" --> Tesoreria
```

| Proyecto | Responsabilidad |
| :--- | :--- |
| `TiendaOnline.Domain` | Entidades POCO, enums y excepciones de negocio curadas para UI. Sin dependencias de infraestructura. |
| `TiendaOnline.Application` | DTOs, interfaces por feature, lógica de aplicación, claves de `AppSettings` y opciones. Solo depende de Domain. |
| `TiendaOnline.Infrastructure` | EF Core/SQL Server, servicios (pagos, imágenes, emails, auditoría, outbox, jobs Hangfire). |
| `TiendaOnline` | Capa web MVC Razor, controllers delgados, policies de autorización, filtros y composition root. |
| `TiendaOnline.Tests` | Tests unitarios y de integración (SQLite in-memory + `WebApplicationFactory`). |
| `TiendaOnline.E2E` | Smoke tests end-to-end con Playwright contra Kestrel real y SQLite temporal. |
| `Tesoreria/Tesoreria.*` | Solución propia con las mismas capas (Domain, Application, Infrastructure, Web + Tests). |

Decisiones transversales:

* **Service layer + split Query/Command** por feature: lecturas con `AsNoTracking` sin `SaveChanges`, escrituras en servicios de comando; los controllers solo orquestan y traducen a mensajes flash tipados.
* **Dinero seguro por defecto:** transacciones y *claims* condicionales para confirmar pagos, cancelar, aprobar transferencias y reembolsar; el doble click o el reintento de un webhook no duplica stock, ventas ni reembolsos. Los errores de dominio usan `DomainException` con mensaje curado y un filtro global; el resto de las excepciones nunca exponen su `Message`.
* **Outbox transaccional:** los eventos a Tesorería se escriben en la misma transacción que el movimiento de dinero; un job de cada minuto los publica con reintentos y un `EventoId` único como idempotencia del consumidor.
* **Auditoría automática** de cambios con contexto del request y retención configurable (24 meses por defecto).
* **Seguridad:** CSP con `script-src 'self'` sin scripts inline, antiforgery en todos los POST, rate limiting por endpoint (login, registro, checkout, carrito, favoritos, 2FA, comprobantes, recuperación/cambio de contraseña, GPS), roles fijados en el servidor, ownership por id de ruta, hashing de contraseñas, 2FA TOTP RFC 6238 con códigos de recuperación de un solo uso, neutralización de fórmulas en CSV y escape HTML en emails.
* **Migraciones y seed** se aplican solos en el boot de producción; el health check valida la base con `SELECT 1`.

### Modelo de datos (resumen)

```mermaid
erDiagram
    Usuario ||--o{ Pedido : realiza
    Usuario ||--o{ Direccion : tiene
    Usuario ||--o| CarritoUsuario : guarda
    Usuario ||--o{ Favorito : marca
    Usuario ||--o{ CodigoRecuperacion : usa
    Usuario ||--o| UbicacionRepartidor : comparte
    Pedido ||--|{ DetallePedido : contiene
    Pedido ||--o{ MovimientoStock : genera
    DetallePedido }o--|| Producto : referencia
    Producto }o--|| Categoria : pertenece
    Producto ||--o{ ProductoImagen : galeria
    Producto ||--o{ OfertaProducto : oferta
    Producto ||--o{ MovimientoStock : registra
    Producto ||--o{ CaracteristicaProducto : ficha
    Categoria ||--o{ CaracteristicaCategoria : define
    CaracteristicaCategoria ||--o{ CaracteristicaProducto : valor
```

Además: `ZonasEnvio` (tarifa por provincia), `CarritosUsuarios` (snapshot JSON por usuario), `EventosOutbox` (eventos pendientes/publicados con `EventoId` único) y `Auditoria` (cambios con contexto y retención). Estados, método de pago y rol se guardan como texto; las agregaciones por columnas con converter se hacen en memoria tras el fetch.

---

## Testing

| Suite | Tests | Stack | Qué cubre |
| :--- | :---: | :--- | :--- |
| **TiendaOnline.Tests** | **535** | xUnit · Moq · SQLite in-memory · `WebApplicationFactory` | Flujo de dinero, máquina de estados, transferencias, carrito y carrito persistido, auth, ofertas, envíos, favoritos, 2FA, reparto y tracking, auditoría, reportes/CSV, outbox y seguridad/CSP |
| **TiendaOnline.E2E** | **5** | xUnit · Playwright · Chromium headless · Kestrel + SQLite temporal | Login admin al panel, compra completa con pago MercadoPago simulado, devolución de stock del admin, transferencia con comprobante, ficha técnica de punta a punta |
| **Tesoreria.Tests** | **123** | xUnit · SQLite in-memory · `WebApplicationFactory` | Invariantes del asiento, contabilizador de los 3 métodos y reembolsos, ingesta idempotente, parser CSV, conciliación y arqueo, API, API key y SSO |

```bash
# Tienda (535 tests) y Tesorería (123 tests)
dotnet test TiendaOnline.sln
dotnet test Tesoreria/Tesoreria.sln

# Smoke E2E (requiere libman restore y Chromium de Playwright)
dotnet test TiendaOnline.E2E/TiendaOnline.E2E.csproj

# Levantar las apps en local
dotnet run --project TiendaOnline
dotnet run --project Tesoreria/Tesoreria.Web
```

Los tests de integración de la tienda corren en serie (un host por vez) y mockean las integraciones externas; los E2E usan usuarios y datos reales seedeados por password y corren contra un servidor Kestrel en loopback. El build queda en **0 warnings** de nullable y `dotnet format --verify-no-changes` es parte del CI.

---

## CI/CD

| Workflow | Disparador | Qué hace |
| :--- | :--- | :--- |
| `dotnet-tests.yml` · **CI TiendaOnline** | Push/PR (ignora solo docs y `Tesoreria/**`) | Formato, audit de CVEs (directos y transitivos), build y los **535 tests**. Job aparte `e2e` en Ubuntu 24.04 (Debug) instala Chromium y corre los **5 smoke Playwright**; no es gate del deploy. |
| `publish.yml` · **CI + Deploy TiendaOnline** | Push a `main` o ejecución manual | Mismo gate en Release (formato, CVEs y 535 tests) → publish win-x86 framework-dependent → Web Deploy a MonsterASP.NET → health check `GET /health` con reintentos. Deploys en serie. |
| `publish-tesoreria.yml` · **CI + Deploy Tesorería** | Cambios en `Tesoreria/**` (y PRs) | Node 24 + `ng build`, formato, CVEs y **123 tests** en Release → genera `appsettings.Production.json` desde secrets → publish → deploy al segundo sitio → health check. |

* Los pushes que solo tocan documentación (`*.md`, `docs/**`) no disparan workflows; los cambios de Tesorería no redeployan la tienda y viceversa.
* El deploy se puede repetir sin cambiar código: pestaña *Actions* → workflow → **Run workflow** (o *Re-run all jobs*).
* Todas las credenciales (Web Deploy, connection strings, API key de Tesorería) viven en **secrets y variables de GitHub**; el repo solo tiene placeholders.
* Los fallos de CI no publican: el deploy solo corre si formato, CVEs y tests pasan en Release.

---

## Galería

Capturas tomadas de la aplicación en producción (diciembre 2026), en escritorio 1440×900 y móvil.

| Inicio | Catálogo |
| :---: | :---: |
| ![Inicio](docs/capturas/home.jpg) | ![Catálogo](docs/capturas/catalogo.jpg) |
| **Ficha de producto** | **Panel de administración** |
| ![Ficha de producto](docs/capturas/producto-ficha.jpg) | ![Panel de administración](docs/capturas/admin-panel.jpg) |
| **Reportes** | **Tesorería** |
| ![Reportes](docs/capturas/admin-reportes.jpg) | ![Panel de Tesorería](docs/capturas/tesoreria-panel.jpg) |

<details>
<summary><strong>Ver todas las capturas</strong></summary>

### Tienda

| Inicio | Modo oscuro |
| :---: | :---: |
| ![Inicio](docs/capturas/home.jpg) | ![Inicio en modo oscuro](docs/capturas/home-oscuro.jpg) |
| **Catálogo** | **Ficha de producto con ficha técnica** |
| ![Catálogo](docs/capturas/catalogo.jpg) | ![Ficha de producto](docs/capturas/producto-ficha.jpg) |
| **Login** | **Carrito** |
| ![Login](docs/capturas/login.jpg) | ![Carrito](docs/capturas/carrito.jpg) |
| **Checkout** | **Favoritos** |
| ![Checkout](docs/capturas/checkout.jpg) | ![Favoritos](docs/capturas/favoritos.jpg) |
| **Mis pedidos** | **Perfil** |
| ![Mis pedidos](docs/capturas/mis-pedidos.jpg) | ![Perfil](docs/capturas/perfil.jpg) |

**Detalle de pedido** con timeline por hitos y seguimiento en vivo:

<img src="docs/capturas/detalle-pedido.jpg" alt="Detalle de pedido con timeline y seguimiento en vivo" width="720" />

**Filtros del catálogo en móvil** (bottom sheet):

<p align="center"><img src="docs/capturas/catalogo-mobile-filtros.jpg" alt="Filtros del catálogo en móvil" width="320" /></p>

### Reparto

![Cola de entregas del repartidor](docs/capturas/repartidor-cola.jpg)

### Administración

| Panel | Reportes |
| :---: | :---: |
| ![Panel](docs/capturas/admin-panel.jpg) | ![Reportes](docs/capturas/admin-reportes.jpg) |
| **Gestión de pedidos** | **Catálogo de productos** |
| ![Pedidos](docs/capturas/admin-pedidos.jpg) | ![Productos](docs/capturas/admin-productos.jpg) |
| **Editar producto** | **Características por categoría** |
| ![Editar producto](docs/capturas/admin-editar-producto.jpg) | ![Características](docs/capturas/admin-caracteristicas.jpg) |
| **Envíos por provincia** | **Movimientos de stock** |
| ![Envíos](docs/capturas/admin-envios.jpg) | ![Stock](docs/capturas/admin-stock.jpg) |
| **Usuarios** | **Categorías** |
| ![Usuarios](docs/capturas/admin-usuarios.jpg) | ![Categorías](docs/capturas/admin-categorias.jpg) |
| **Auditoría** | **Diff legible de un cambio** |
| ![Auditoría](docs/capturas/admin-auditoria.jpg) | ![Detalle de auditoría](docs/capturas/admin-auditoria-detalle.jpg) |

### Tesorería

| Panel | Libro mayor |
| :---: | :---: |
| ![Panel de Tesorería](docs/capturas/tesoreria-panel.jpg) | ![Libro mayor](docs/capturas/tesoreria-libro.jpg) |
| **Conciliación** | **Balance de sumas y saldos** |
| ![Conciliación](docs/capturas/tesoreria-conciliacion.jpg) | ![Balance](docs/capturas/tesoreria-balance.jpg) |

</details>

---

## Autor

**Pablo Igei Nakagawa** — [Email](mailto:pabloigeinaka@gmail.com) · [LinkedIn](https://www.linkedin.com/in/pablo-igei-nakagawa-4aaa06367)
