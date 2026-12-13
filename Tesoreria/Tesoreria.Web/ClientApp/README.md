# Tesorería — backoffice (Angular)

Front del backoffice financiero de TechStore (Angular 22 + Material). Se sirve desde
`Tesoreria.Web`: el build de producción emite directo a `../wwwroot`, que viaja con el
publish de la app .NET (el hosting no tiene Node).

## Desarrollo

```bash
npm ci
npm start     # dev server con proxy a https://localhost:7103 para /api y /sso
```

Levantá antes la API: `dotnet run --project ../../Tesoreria.Web` (HTTPS en el puerto 7103).
La sesión se abre desde la tienda: un admin entra por el menú *Tesorería* del panel y el
redirect del SSO deja la cookie `Tesoreria.Auth` en este origen.

## Build

```bash
npm run build   # sale a Tesoreria.Web/wwwroot (gitignoreado)
```

El CI corre `npm ci` + `npm run build` antes del gate de .NET y del deploy
(`.github/workflows/publish-tesoreria.yml`).
