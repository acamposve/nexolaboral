# F0.3 — Riesgos y limitaciones

Estado: verificado en el PR #5 (`feat/f0-3-platform-hardening-and-sdk-contract`). Este documento
registra qué se probó, qué queda pendiente y qué riesgos acepta la fase F0.3 de hardening.

## Qué se implementó y verificó

| Área | Implementación | Verificación |
|---|---|---|
| Retención de idempotencia | `IdempotencyRetentionJob` (BackgroundService) purga `platform.idempotency_keys` expiradas en la conexión admin; intervalo y gracia configurables (`IdempotencyRetention`); deshabilitado en Development | Integration test `Expired_idempotency_key_does_not_rehydrate_the_old_response`: una clave expirada y purgada ejecuta la mutación de nuevo (nuevo tenant, sin header `Idempotency-Replayed`) y audita el cambio |
| Rate limiting | `PlatformRateLimiting` con `Microsoft.AspNetCore.RateLimiting` (sin dependencias nuevas): particiones por actor+IP en `/v1/admin` y `/v1/admin/changes`, y por app+tenant+IP en `/v1/entitlements/evaluate`; 429 con `problem+json`, `Retry-After` y `X-Correlation-ID`; límites configurables (`RateLimiting`) | Integration tests `Admin_burst_gets_429…` y `Evaluate_burst_gets_429…` contra host aislado con límites pequeños |
| Dashboard | Paginación de auditoría por cursor (`occurredBefore` = último `occurredAt`, exclusivo), page size 25/50/100/200; alta/edición de tenants, planes y features; confirmación explícita de reintento idempotente ante fallo ambiguo (503 o error de red) | `npm run build` (tsc + vite) y Vitest 9/9, incluidos 4 tests nuevos del cursor de paginación |
| Contrato de integración | `docs/SDK_INTEGRATION_CONTRACT.md` + `sdk/typescript/entitlements-client.ts` (middleware de referencia sin dependencias): caché TTL ≤ 60 s clampeada, fail-closed sin cachear errores, kill switch nunca cacheado, correlación y timeout | 7 tests de Vitest del SDK (caché, fail-closed por red/5xx/cuerpo malformado, kill switch, clamp de TTL, headers) |

Resultados de la verificación de este PR:

- `dotnet build` Release: 0 warnings, 0 errores.
- Unit tests: 30/30.
- Integration tests contra PostgreSQL 18 (Docker): 16/16.
- `dotnet format --verify-no-changes`: sin cambios.
- OpenAPI (Redocly): válida (2 warnings preexistentes de ejemplo de servidor).
- `docker compose -f deploy/compose.stage.yml config`: válido con variables de entorno provistas.
- Dashboard: `tsc --noEmit` + `vite build` OK; Vitest 9/9.
- SDK: `tsc --noEmit` OK; Vitest 7/7.

## Pendientes y riesgos aceptados

1. **El job de retención no corre en Development.** Se deshabilitó para no exigir base de datos en
   el arranque local. Riesgo: una base de desarrollo acumula filas expiradas; mitigación: el
   purgado es lazy en `ExecuteIdempotentAsync` (una fila expirada se elimina y re-ejecuta), así
   que la corrección funcional no depende del job.
2. **Rate limiting en memoria por instancia.** Las particiones viven en el proceso; si el API
   escala horizontalmente detrás de Caddy, el límite efectivo se multiplica por réplicas. Para F0
   (una sola instancia en un droplet) es aceptable; escalar requeriría un store distribuido
   (Redis) y un ADR.
3. **La ventana de rate limit es fija.** Un cliente puede superar el límite transitoriamente en el
   borde de dos ventanas (hasta 2× el permiso). Se acepta por simplicidad; un sliding window o
   token bucket sería más justo.
4. **La partición de evaluación usa app+tenant+IP.** Un app que evalúa para muchos tenants desde
   una IP comparte presupuesto por tenant, no global; un abuso desde una IP nueva arranca con
   presupuesto fresco. El kill switch y el TTL de token limitan el daño.
5. **El dashboard no tiene pruebas E2E de navegador.** La confirmación de reintento y los
   formularios se verificaron por build y tests unitarios de las funciones puras; no hay Playwright
   ni pruebas de navegador real (igual que F0.1/F0.2, queda para una fase con elección formal de UI).
6. **El SDK es de referencia, no un paquete publicado.** No hay registro npm ni versionado
   semántico; las apps lo copian o lo referencian por path cuando integren. Publicarlo a un
   registry es una decisión posterior.
7. **El cursor de auditoría puede saltar filas con `occurred_at` idéntico.** El API ordena por
   `occurred_at DESC` sin desempate por id; dos cambios en el mismo microsegundo podrían omitirse
   entre páginas. Mitigación futura: cursor compuesto `(occurred_at, id)` en el API.
8. **El reintento idempotente del dashboard re-ejecuta el handler, no la misma petición HTTP.**
   Genera una nueva Idempotency-Key, por lo que el API la trata como una mutación nueva. Es
   seguro para toggles (idempotentes por diseño) pero no reproduce la respuesta original; el
   texto del banner lo aclara al operador.
9. **Los límites por defecto (60/min admin, 300/min evaluate) son una estimación.** Deben
   calibrarse con métricas reales de stage antes de producción.
10. **`IdempotencyRetentionJob` usa `TimeProvider.System`.** Los tests no cubren el scheduling del
    timer (solo el DELETE), porque inyectar tiempo en un BackgroundService requeriría refactorizar
    el host; el SQL del purgado sí está probado.
