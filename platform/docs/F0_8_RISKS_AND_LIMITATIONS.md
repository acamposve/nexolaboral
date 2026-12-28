# F0.8 — Riesgos y limitaciones

Estado: verificado en el PR #10 (`feat/f1-stage-smoke-and-fail-closed-guards`). Registra qué se
probó, qué queda pendiente y qué riesgos acepta esta fase de preparación de F1.

## Qué se implementó y verificó

| Área | Implementación | Verificación |
|---|---|---|
| Guardas de configuración F1 | `deploy/stage-f1/validate-env.sh`: valida `deploy/.env` antes de levantar el stack; rechaza placeholders `REPLACE_WITH_*`, el placeholder inválido `172.0.0.1` en `PLATFORM_KNOWN_PROXIES`, rangos (`0.0.0.0/0`), wildcards e IPs malformadas; exige las 10 variables obligatorias y secretos ≥ 32 caracteres | Probado localmente con 7 fixtures (placeholders, proxy placeholder, rango, IP inválida, IP válida, multi-IP, env completo): los inválidos salen 1 con mensaje por problema, el válido sale 0. Referenciado como paso obligatorio en `deploy/stage-f1/README.md`, `SMOKE_CHECKLIST.md`, `FORWARDED_HEADERS.md`, el header de `deploy/compose.stage.yml` y `env.stage-f1.example` |
| Evidencia de auditoría con filtros combinados | Test de integración `Audit_pagination_with_tenant_app_and_bounded_window_is_complete`: 10 filas insertadas (5 de `avila` al mismo timestamp, 3 de `convenciones` a otro, 2 fuera de ventana), paginación compuesta con `tenantId` + `appKey` + `occurredAfter` + `occurredBefore` + cursor `(occurred_at, id)`, límite 3 | 21/21 en la suite de integración PG18; verifica 5 ids únicos sin duplicados ni saltos en 2 páginas (3+2), `appKey=avila` en cada fila, y las 3 filas de `convenciones` recuperables con su propio filtro (sin solapamiento entre apps) |
| Preparación de contrato para Convenciones | `docs/F1_CONVENCIONES_INTEGRATION_PLAN.md`: endpoints (`POST /v1/entitlements/evaluate`), headers (`Authorization: Bearer v1.*`, `X-Correlation-ID`), TTLs (900 s token, 60 s skew, caché ≤ 60 s), reglas SDK (fail-closed, kill switch sin cachear, 429 sin reintento), mapeo 1:1 `tenant↔company` y 10 criterios de aceptación para el PR en `convencion-aspire-ai` | Documento de contrato; no modifica ningún repo de aplicación. Alineado con `SDK_INTEGRATION_CONTRACT.md`, `F1_STAGE_ADMISSION_CHECKLIST.md` y ADR-001..004 |

Resultados de la verificación de este PR (local, misma matriz que CI):

- `dotnet build NexoLaboral.slnx -c Release -warnaserror`: 0 warnings, 0 errores.
- `dotnet format --verify-no-changes`: sin cambios.
- Unit tests plataforma: 30/30.
- SDK .NET unit tests: 13/13.
- Integration tests contra PostgreSQL 18 (Docker, `scripts/test-integration.sh`): 21/21 (20
  previos + 1 nuevo). Nota de entorno local: en Windows el script requiere `MSYS_NO_PATHCONV=1`
  (Git Bash convierte `/scripts/migrate.sh` en una ruta del host y el contenedor no encuentra el
  script); en CI (Linux) corre sin ese ajuste.
- OpenAPI (Redocly 1.34.4, `--skip-rule=operation-4xx-response`): válida (2 warnings cosméticos
  preexistentes).
- `docker compose -f deploy/compose.stage.yml config --quiet`: válido.
- Dashboard: `npm ci` + `vite build` OK; Vitest 10/10.
- SDK TypeScript: `npm ci` desde el lockfile + `tsc --noEmit` OK; Vitest 7/7.
- CI en `main` (commit 10f9fd2, merge del PR #9): run #19 "completed successfully" con los 8 jobs
  de la matriz (build+format+unit, integration PG18, migrations, dashboard, SDK .NET, SDK TS,
  Redocly, compose config).

## Pendientes y riesgos aceptados

1. **`validate-env.sh` es una guarda de proceso, no un enforcement del runtime.** El compose
   sigue validando con `:?` las variables obligatorias, pero nada impide técnicamente ejecutar
   `docker compose up` sin correr el script primero; el guard es procedimental (documentado como
   paso obligatorio) y no un hook de compose. Un hook nativo de compose para validar el env file
   no existe en la versión soportada.
2. **La validación de IPv4 del script es IPv4-only.** `PLATFORM_KNOWN_PROXIES` con IPv6 (p. ej.
   `fd00::5`) sería rechazada como "no es una IPv4 válida" aunque sea sintácticamente válida; en
   stage se usa IPv4 de la red docker `platform-edge`, así que el caso no se presenta hoy, pero
   una red IPv6 requeriría extender el script.
3. **El test de filtros combinados usa datos sintéticos.** Inserta 10 filas con timestamps
   controlados; no cubre concurrencia de escritura real ni volúmenes de producción. El empate de
   timestamps se ejercita con 5 filas al mismo `occurred_at` (el caso que motivó el cursor
   compuesto de F0.4/F0.6). Hallazgo del diseño del test: el endpoint rechaza con 500 un request
   con `occurredBefore` duplicado (fin de ventana + cursor); el cursor debe reutilizar el
   parámetro `occurredBefore` (el fin de ventana sólo aplica a la primera página). Comportamiento
   aceptado: el binding de ASP.NET no tolera claves duplicadas para `DateTimeOffset?`; un cliente
   que pagine con ventana + cursor debe reutilizar `occurredBefore` para el cursor, como ya hacen
   los tests de F0.4/F0.7.
4. **El plan de Convenciones es contrato, no implementación.** Los criterios de aceptación de
   `docs/F1_CONVENCIONES_INTEGRATION_PLAN.md` se verifican cuando se abra el PR en
   `convencion-aspire-ai`; este PR no toca ese repo ni puede garantizar su cumplimiento.
5. **CI del PR #10 aún no corrido al momento de escribir este documento.** El estado 8/8
   verificado corresponde a `main` (run #19 del merge del PR #9). El run del PR #10 debe quedar
   en verde antes del merge; se registra como pendiente del revisor.
6. **Heredado de F0.7:** el análisis de planes de auditoría usa datos sintéticos (100k filas, sin
   `pgbench`); el paquete `deploy/stage-f1/` es plantilla no probada contra un stage real con TLS.
7. **Heredado de F0.5:** KnownProxies estático y manual; validación del pase de IP manual en
   stage; sin reintento ante 429 en los SDKs.
8. **Heredado de F0.4:** el SDK .NET no distingue cancelación del llamador de timeout; la caché
   del SDK es por capability, no por (app, tenant).
