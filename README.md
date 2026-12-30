# NexoLaboral monorepo

Monorepo local de convergencia M5.1. Reúne la plataforma y las tres aplicaciones con su
historial de Git:

```text
platform/              Plataforma NexoLaboral (API, dashboard, SDK, DB y deploy/)
apps/convenciones/     Convención Aspire AI
apps/bplaboral/        BP Laboral
apps/avila/            Ávila ERP
```

`platform/deploy/` permanece dentro de `platform/` en esta fase para que el Compose y sus
scripts conserven las rutas relativas. Los workflows de CI y operación viven en
`.github/workflows/` y usan filtros por subárbol.
