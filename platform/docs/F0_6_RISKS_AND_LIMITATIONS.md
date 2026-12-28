# F0.6 — Riesgos y limitaciones

Estado: verificado en el PR #8 (`feat/f0-6-ci-sdk-matrix-and-index-plan`). Registra qué se probó,
qué queda pendiente y qué riesgos acepta la fase F0.6.

## Qué se implementó y verificó

| Área | Implementación | Verificación |
|---|---|---|
| Matriz completa en CI | Jobs nuevos en `.github/workflows/ci.yml`: `sdk-dotnet` (restore/build `-warnaserror`/test del proyecto de tests del SDK .NET), `sdk-typescript` (`npm install --no-save`, `tsc --noEmit`, `vitest run`) y `openapi` (Redocly 1.34.4 con `--skip-rule=operation-4xx-response`, los 6 warnings preexistentes de operaciones sin 4xx documentados) | Lint local verde (2 warnings cosméticos: `info-license`, `no-server-example.com`); los checks existentes no cambian |
| Índice del cursor de auditoría | Migración `0006_audit_cursor_index.sql`: índice compuesto `entitlement_changes_cursor_idx (occurred_at DESC, id DESC)` para el keyset cursor de `/v1/admin/changes` | EXPLAIN ANALYZE en PostgreSQL 18.7 con 100k filas: sin índice, Index Scan + Incremental Sort (6.1 ms, 7360 buffers); con índice, Index Only Scan (0.67 ms, 57 buffers, ~9× más rápido, ~130× menos I/O). Caso de empate verificado: el cursor sobre timestamp compartido también resuelve por Index Only Scan. Migración registrada en `schema_migrations` y aplicada por `scripts/test-integration.sh` (19/19) |
| Runbook de admisión F1 | `docs/F1_STAGE_ADMISSION_CHECKLIST.md`: orden Convenciones → BP Laboral → Ávila ERP con precondiciones de toggles/RLS por app, alineado con ADR-002 (mapeo 1:1 de Convenciones, RLS obligatoria de BP) y ADR-003 (kill switches antes de flags) | Documento operativo; los checkboxes de apps se ejecutan en sus propios repositorios |

Resultados de la verificación de este PR (local, misma matriz que CI):

- `dotnet build NexoLaboral.slnx -c Release -warnaserror`: 0 warnings, 0 errores.
- Unit tests plataforma: 30/30.
- SDK .NET unit tests: 13/13.
- Integration tests contra PostgreSQL 18 (Docker, `scripts/test-integration.sh`): 19/19, con la
  migración `0006_audit_cursor_index` aplicada en la corrida.
- `dotnet format --verify-no-changes`: sin cambios.
- OpenAPI (Redocly 1.34.4, `--skip-rule=operation-4xx-response`): válida (2 warnings cosméticos
  preexistentes: `info-license`, `no-server-example.com`).
- `docker compose -f deploy/compose.stage.yml config --quiet`: válido.
- Dashboard: `tsc` + `vite build` OK; Vitest 10/10.
- SDK TypeScript: `tsc --noEmit` OK; Vitest 7/7.

## Pendientes y riesgos aceptados

1. **El índice del cursor no se creó `CONCURRENTLY`.** Decisión deliberada: la tabla de auditoría
   es pequeña en F0 y el migrador corre en ventana de mantenimiento. Para una tabla grande en
   producción, aplicar `CREATE INDEX CONCURRENTLY` (fuera de transacción) en su lugar; la
   migración lo documenta.
2. **Los warnings de Redocly no se eliminaron, se acotaron.** `operation-4xx-response` se salta
   por regla en CI (6 operaciones sin 4xx documentado); `info-license` y `no-server-example.com`
   siguen como warnings cosméticos. Documentar los 4xx y añadir licencia/servidores reales es
   trabajo de contrato, no de CI.
3. **El EXPLAIN se corrió con datos sintéticos.** 100k filas con distribución uniforme de
   timestamps y un solo tenant. La forma del plan (Index Only Scan) es estable, pero los números
   absolutos variarán con el volumen y la correlación real de datos. No se midió con `pgbench`.
4. **El runbook F1 es un checklist, no automatización.** Los precondiciones de apps (RLS de BP,
   integración de SDK, enforcement en comandos de Ávila) viven en los repos de las apps y no se
   tocan desde la plataforma. La evidencia de cada checkbox se registra en el PR de admisión.
5. **La excepción de stage de BP Laboral sigue vigente hasta su admisión.** El droplet de prueba
   con filtros EF (sin RLS) puede operar hasta entonces; la plataforma no le emite tokens
   multi-tenant ni tenants de clientes antes de RLS probada (ADR-002 §3).
6. **`sdk-typescript` usa `npm install --no-save` porque el paquete no tiene lockfile.** El
   dashboard sí (`npm ci`). Generar `package-lock.json` para el SDK TS es un pendiente menor;
   hasta entonces el job de CI no tiene caché de dependencias.
7. **Heredado de F0.5:** KnownProxies estático y manual; validación del pase de IP manual en
   stage; sin reintento ante 429 en los SDKs; sin índice dedicado ya resuelto (este PR cierra ese
   pendiente).
8. **Heredado de F0.4:** el SDK .NET no distingue cancelación del llamador de timeout; la caché
   del SDK es por capability, no por (app, tenant).
