# F0.7 — Riesgos y limitaciones

Estado: verificado en el PR #9 (`feat/f1-readiness-and-sdk-lockfile`). Registra qué se probó,
qué queda pendiente y qué riesgos acepta la fase F0.7.

## Qué se implementó y verificó

| Área | Implementación | Verificación |
|---|---|---|
| Lockfile del SDK TypeScript | `sdk/typescript/package-lock.json` (lockfile v3, sólo devDependencies: typescript 5.9.3, vitest 5.1.2); job `sdk-typescript` de CI migrado a `npm ci` con caché npm (`cache-dependency-path`) | `npm ci` + `tsc --noEmit` + Vitest 7/7 en local; el job de CI usa el lockfile |
| Revisión de índices de auditoría | EXPLAIN ANALYZE en PostgreSQL 18.7 con 100k filas (2 tenants, 30 días) del query real de `/v1/admin/changes` con cada combinación de filtros | Conclusión: **no hace falta índice adicional**. `correlation_id` → índice parcial `correlation_idx`; `tenant_id` + ventana → `tenant_time_idx`; `app_id` (join por `apps_key_key`) → `app_time_idx`; sin filtros → `cursor_idx` (F0.6). Todos los planes sub-milisegundo. Prueba de integración nueva `Audit_cursor_pagination_works_with_tenant_and_window_filters`: 6 filas al mismo timestamp paginadas de a 2 con `tenantId` + `occurredAfter` + cursor, 6 ids únicos sin duplicados |
| Paquete de arranque F1 | `deploy/stage-f1/`: `env.stage-f1.example` (plantilla de variables/secretos sin valores reales), `SMOKE_CHECKLIST.md` (humo de Convenciones: mapeo 1:1 `tenant↔company`, kill switch del worker antes de flags), `FORWARDED_HEADERS.md` (contrato `X-Forwarded-For`/`KnownProxies` para Caddy), `README.md` | Plantillas sin secretos reales; el checklist referencia ADR-002 §3 y `docs/F1_STAGE_ADMISSION_CHECKLIST.md` |

Resultados de la verificación de este PR (local, misma matriz que CI):

- `dotnet build NexoLaboral.slnx -c Release -warnaserror`: 0 warnings, 0 errores.
- Unit tests plataforma: 30/30.
- SDK .NET unit tests: 13/13.
- Integration tests contra PostgreSQL 18 (Docker, `scripts/test-integration.sh`): 20/20.
- `dotnet format --verify-no-changes`: sin cambios.
- OpenAPI (Redocly 1.34.4, `--skip-rule=operation-4xx-response`): válida (2 warnings cosméticos
  preexistentes).
- `docker compose -f deploy/compose.stage.yml config --quiet`: válido.
- Dashboard: `tsc` + `vite build` OK; Vitest 10/10.
- SDK TypeScript: `npm ci` desde el lockfile nuevo + `tsc --noEmit` OK; Vitest 7/7.

## Detalle del análisis de planes (PostgreSQL 18.7, 100k filas)

| Consulta | Plan elegido | Tiempo |
|---|---|---|
| `correlation_id` + ventana + cursor | Index Scan `correlation_idx` (parcial) | 0.19 ms |
| `tenant_id` + ventana + cursor | Index Scan `tenant_time_idx` + Incremental Sort | 0.16 ms |
| `app_id` (join por key) + ventana + cursor | Nested Loop con `app_time_idx` | 0.23 ms |
| Sin filtros (sólo cursor) | Index Only Scan `cursor_idx` | 0.67 ms (medido en F0.6) |

Los índices existentes cubren todos los caminos de filtro; el índice compuesto de F0.6 resuelve
el caso sin filtros y el empate del cursor. No se requiere migración nueva en este PR.

## Pendientes y riesgos aceptados

1. **El análisis de planes usa datos sintéticos.** 100k filas con distribución uniforme y dos
   tenants; la forma del plan es estable pero los tiempos absolutos variarán con el volumen y la
   correlación real. No se midió con `pgbench` ni con datos de producción.
2. **El paquete `deploy/stage-f1/` es plantilla, no despliegue.** `env.stage-f1.example` no fue
   probado contra un stage real con TLS; el checklist de humo de Convenciones se ejecutará en la
   admisión real y puede requerir ajustes (p. ej. nombres de contenedores o del servicio).
3. **`PLATFORM_KNOWN_PROXIES` en la plantilla usa un placeholder inválido a propósito**
   (`172.0.0.1`): obliga a reemplazarlo por la IP real de Caddy antes de arrancar; el compose
   valida igual porque la API simplemente no procesa forwarded headers si la IP no coincide.
4. **El kill switch del worker de Convenciones se verifica del lado plataforma.** Que el worker
   de la app respete la decisión (`allowed: false`) se prueba en el repositorio de Convenciones;
   este paquete no toca ese repo.
5. **El lockfile del SDK TS fija devDependencies de test.** `typescript` y `vitest` quedan
   pineados con integridad; actualizarlos es un cambio consciente del lockfile. El paquete sigue
   siendo `private` y no se publica a registry.
6. **Heredado de F0.6:** warnings de Redocly acotados pero no eliminados (`operation-4xx-response`
   saltado por regla; `info-license` y `no-server-example.com` cosméticos); EXPLAIN sin `pgbench`.
7. **Heredado de F0.5:** KnownProxies estático y manual; validación del pase de IP manual en
   stage; sin reintento ante 429 en los SDKs.
8. **Heredado de F0.4:** el SDK .NET no distingue cancelación del llamador de timeout; la caché
   del SDK es por capability, no por (app, tenant).
