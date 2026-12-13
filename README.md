# Tienda de Componentes de PC

Sistema de gestión para una tienda de hardware, desarrollado bajo el patrón de **Arquitectura Limpia** con **ASP.NET Core 10 (LTS)**, con suite de tests y deploy continuo a producción.

[![CI](https://github.com/PabloIgeiNakagawa/TiendaOnline/actions/workflows/dotnet-tests.yml/badge.svg)](https://github.com/PabloIgeiNakagawa/TiendaOnline/actions/workflows/dotnet-tests.yml)
[![Deploy](https://github.com/PabloIgeiNakagawa/TiendaOnline/actions/workflows/publish.yml/badge.svg)](https://github.com/PabloIgeiNakagawa/TiendaOnline/actions/workflows/publish.yml)

---

## Sitio en vivo

Probá la aplicación acá: [http://techstoreargentina.runasp.net](http://techstoreargentina.runasp.net) (hosting MonsterASP.NET, deploy automático vía GitHub Actions).

### Cuentas de prueba
| Rol | Email | Password |
| :--- | :--- | :--- |
| **Administrador** | admin@gmail.com | 1234 |
| **Repartidor** | repartidor@gmail.com | 1234 |
| **Cliente** | usuario@gmail.com | 1234 |

---

## Stack tecnológico
* **Backend:** ASP.NET Core 10 (LTS) con C#.
* **Base de datos:** SQL Server + Entity Framework Core 10 (Code First).
* **Frontend:** Razor Views + Bootstrap 5.3.3, JavaScript.
* **Jobs en segundo plano:** Hangfire (emails transaccionales, vencimiento de pedidos, retención de auditoría y outbox hacia Tesorería).
* **Testing:** xUnit + Moq + SQLite in-memory (482 tests unitarios y de integración) + 5 smoke E2E con Playwright en CI; 108 tests propios de Tesorería.
* **Integraciones:** MercadoPago (checkout), Google OAuth (login), Cloudinary (imágenes), Resend (emails).

---

## Arquitectura y calidad
* **Service Layer Pattern:** la lógica de negocio vive en servicios inyectados; los controladores quedan delgados (*thin controllers*).
* **Clean Architecture** en capas: Domain, Application, Infrastructure, Web y Tests.
* **Tests:** 488 casos (flujo de dinero, carrito, autenticación, favoritos, 2FA, envíos, ofertas, reparto y tracking) que corren en CI y como gate del deploy.

---

## CI/CD
Cada push a `main` ejecuta el pipeline de GitHub Actions (`.github/workflows/publish.yml`, *CI + Deploy TiendaOnline*):

1. Gate de calidad: formato (`dotnet format`), audit de CVEs y los 488 tests; si algo falla, no se publica nada.
2. Publish del proyecto web en Release (win-x86, framework-dependent).
3. Upload a producción vía Web Deploy; el sitio queda actualizado en menos de 3 minutos.

Para redeployar sin cambiar código: pestaña *Actions* → *CI + Deploy TiendaOnline* → **Run workflow**, o **Re-run all jobs** sobre un run anterior. Las credenciales del deploy están en secrets del repositorio, no en el código.

---

## Funcionalidades

### Seguridad y roles
* Autenticación basada en cookies y roles (RBAC).
* Hashing de contraseñas.
* Protección de usuarios inactivos y rol de registro resuelto en el servidor.
* **2FA para administradores** con TOTP (app autenticadora), códigos de recuperación de un solo uso y challenge obligatorio en el login (password y Google).
* Gestión de perfiles y auditoría de acciones de usuarios.

### E-commerce y carrito
* Catálogo con búsqueda en vivo, filtros, ofertas, galería de imágenes y ficha técnica por categoría.
* **Favoritos**: corazón en catálogo y ficha, página propia con los productos guardados y badge en el header (solo usuarios logueados).
* Carrito persistido en base de datos para usuarios logueados (sesión para anónimos), con validación de stock y refresco de precio en cada lectura.
* Checkout en una sola página: envío a domicilio por provincia o retiro, y pago por MercadoPago o transferencia con comprobante.
* Reserva de stock al confirmar el pago y movimiento de stock trazable.
* Emails transaccionales por Hangfire y cancelación automática de pedidos pendientes de pago (24 h).

### Administración
* Dashboard y reportes con gráficos (ventas, top productos/clientes, stock inmovilizado, tiempos de preparación).
* Export CSV del listado de pedidos con los mismos filtros; panel de auditoría con diff legible y export.
* Gestión de productos, pedidos, usuarios, stock, categorías, características de la ficha técnica, ofertas, envíos y configuración de la tienda.
* Asignación de repartidor y aprobación/rechazo de comprobantes de transferencia.

### Reparto
* Cola de entregas para el rol Repartidor, con toma/liberación de pedidos y atajos de mapa y WhatsApp.
* Seguimiento en vivo: el repartidor comparte su GPS y el cliente ve la posición en un mapa Leaflet/OpenStreetMap mientras el pedido está en camino.

### Tesorería (segunda app, en desarrollo)
* Ledger financiero de doble entrada con asientos inmutables (los reembolsos se registran como contra-asiento) y plan de cuentas propio.
* Se alimenta por eventos desde la tienda con un outbox transaccional e idempotencia por `EventoId`; no lee la base de la tienda.
* Conciliación de liquidaciones MercadoPago y extractos bancarios por CSV, más arqueo de caja: importación idempotente por hash, matching por transacción o monto/fecha, estados `Conciliado`/`ConDiferencia`/`Ambiguo` y cuenta de ajuste sugerida (la conciliación no mueve el ledger).
* API interna protegida por API key (fail-closed) y 108 tests propios sobre SQLite in-memory con `WebApplicationFactory`.

### Interfaz
* Tema claro/oscuro persistente en local storage.
* Responsive para móvil, tablet y escritorio.

### Imágenes
* Almacenamiento y optimización de imágenes de productos en Cloudinary.
* El servicio de imágenes vive en Infrastructure: cambiar de proveedor no toca la lógica de negocio.

---

## Galería

<details>
<summary>Ver capturas de pantalla</summary>

### Inicio
<img alt="Inicio" src="https://github.com/user-attachments/assets/a267d4f3-8caa-46da-bab0-5793e3ba5f05" style="max-width: 100%;" />
<img alt="Inicio 2" src="https://github.com/user-attachments/assets/126a0697-ef6b-488e-a08e-ba920f3a37cf" style="max-width: 100%;" />
<img alt="Inicio 3" src="https://github.com/user-attachments/assets/772c6c3a-dfe4-4497-ae75-787e2212fff1" style="max-width: 100%;" />

### Login
<img alt="Login" src="https://github.com/user-attachments/assets/9de55ddc-162f-4484-9dc1-27ced42ee388" style="max-width: 100%;" />

### Productos
<img alt="Productos" src="https://github.com/user-attachments/assets/d6fbd8e9-3563-4e43-b91c-b8b6147bf107" style="max-width: 100%;" />

### Carrito
<img alt="Carrito" src="https://github.com/user-attachments/assets/0cdda37c-84ca-4019-93e3-6902cdbf62a8" style="max-width: 100%;"/>

### Pedido
<img alt="Pedido" src="https://github.com/user-attachments/assets/680e1daf-efe5-4ff3-aeb7-a44cdbb49e90" style="max-width: 100%;" />
<img alt="Pedido 2" src="https://github.com/user-attachments/assets/36abea9a-273c-48d0-b8a8-99cadb2021c1" style="max-width: 100%;" />

### Mis pedidos
<img alt="Mis pedidos" src="https://github.com/user-attachments/assets/4290bd0a-fd62-4152-afbd-68aa6d20b975" style="max-width: 100%;" />

### Seguimiento de pedido
<img alt="Seguimiento pedido" src="https://github.com/user-attachments/assets/3eed960e-ab09-4215-aa0d-490fb822d4cd" style="max-width: 100%;" />
<img alt="Seguimiento pedido 2" src="https://github.com/user-attachments/assets/76b2df51-5f4e-434e-9d4f-015fb6bec8ba" style="max-width: 100%;" />
<img alt="Seguimiento pedido 3" src="https://github.com/user-attachments/assets/4c93b016-cff4-4029-98a2-7b94d40ae807" style="max-width: 100%;" />
<img alt="Seguimiento pedido 4" src="https://github.com/user-attachments/assets/995e9733-b9bb-4bc1-b69b-ba0665f1c7c5" style="max-width: 100%;" />
<img alt="Seguimiento pedido 5" src="https://github.com/user-attachments/assets/2e0fcf3f-f64e-48c3-aa9b-9c6d14ff7877" style="max-width: 100%;" />

### Panel de administrador

#### Inicio
<img alt="Inicio admin" src="https://github.com/user-attachments/assets/3ccfa318-af45-4903-8969-36ba964da382" style="max-width: 100%;" />

#### Dashboards
Reportes con gráficos, métricas y tablas; export CSV por reporte o ZIP con todos, e impresión del dashboard a PDF desde el botón Imprimir.
<img alt="Dashboards" src="https://github.com/user-attachments/assets/0943b4f9-44bc-4158-9373-7849ff2d04e4" style="max-width: 100%;" />
<img alt="Dashboards 2" src="https://github.com/user-attachments/assets/3b5e7cdc-36a0-47ca-a3bd-2c74bb1101db" style="max-width: 100%;" />

#### Gestión de productos
<img alt="Gestión de productos" src="https://github.com/user-attachments/assets/65d7d76d-a319-4114-b52d-af8d072b3a6d" style="max-width: 100%;" />

#### Agregar producto
<img alt="Agregar producto" src="https://github.com/user-attachments/assets/a1bdd4a7-37b5-4d51-8b96-1e61965a3041" style="max-width: 100%;" />
<img alt="Agregar producto 2" src="https://github.com/user-attachments/assets/5111cde9-6a33-4544-8b7e-a5e299efd39f" style="max-width: 100%;" />

#### Gestión de categorías
<img alt="Gestión de categorías" src="https://github.com/user-attachments/assets/176b9a2a-1e1f-4b55-bfff-1cb02e901e78" style="max-width: 100%;" />

#### Nueva categoría
<img alt="Nueva categoría" src="https://github.com/user-attachments/assets/f8d5e5e7-51b0-4b54-9843-1ed84dfab374" style="max-width: 100%;" />

#### Gestión de usuarios
<img alt="Gestión de usuarios" src="https://github.com/user-attachments/assets/2a91f01b-eda6-4e23-9d4e-b7a35871f351" style="max-width: 100%;" />

#### Crear usuario
<img alt="Crear usuario" src="https://github.com/user-attachments/assets/5f407949-6a73-47c1-9818-5589e98d07c5" style="max-width: 100%;" />

#### Gestión de pedidos
<img alt="Gestión de pedidos" src="https://github.com/user-attachments/assets/2efded69-217b-4e18-8444-a117300dcc8d" style="max-width: 100%;" />

#### Auditoría
<img alt="Auditoría" src="https://github.com/user-attachments/assets/ee84d40f-587f-4c62-955b-e4185646d318" style="max-width: 100%;" />

</details>

### Modelo de datos (DER)
<img alt="DER" src="https://github.com/user-attachments/assets/b0c1d18a-90a2-467f-ac41-a36051cad8af" style="max-width: 100%;" />

---

## Autor

**Pablo Igei Nakagawa** — [Email](mailto:pabloigeinaka@gmail.com) · [LinkedIn](https://www.linkedin.com/in/pablo-igei-nakagawa-4aaa06367)
