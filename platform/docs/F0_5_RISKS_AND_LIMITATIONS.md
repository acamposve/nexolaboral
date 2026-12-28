# F0.5 — Riesgos y limitaciones

Estado: verificado en el PR #7 (`feat/f0-5-proxy-wiring-and-contract-tests`). Registra qué se
probó, qué queda pendiente y qué riesgos acepta la fase F0.5.

## Qué se implementó y verificó

| Área | Implementación | Verificación |
|---|---|---|
| Cableado seguro de borde (stage) | `deploy/Caddyfile.stage` documenta el contrato de proxy de confianza (Caddy setea `X-Forwarded-For`/`X-Forwarded-Proto`; la API sólo confía en emisores en `ForwardedHeaders:KnownProxies`); `deploy/compose.stage.yml` documenta que `PLATFORM_KNOWN_PROXIES` es la única vía de confianza y que `PLATFORM_TEST_MIGRATOR_CONNECTION` es de tests, nunca del compose; `deploy/README.md` agrega la guía "Validación del pase de IP real (F0.5)" | `caddy validate` OK; `docker compose config --quiet` OK; KnownProxies no se relajó (sigue opt-in por `PLATFORM_KNOWN_PROXIES`, sin wildcard ni `AcceptAllHeaders`) |
| Pruebas de borde de auditoría | 2 integration tests nuevos en `AdminIntegrationTests`: `Audit_cursor_without_occurred_before_is_rejected_with_400` (400 `invalid_audit_cursor`) y `Audit_listing_is_descending_and_ties_break_by_id_descending` (orden estricto `(occurred_at DESC, id DESC)` con empates forzados) | Integration suite contra PostgreSQL 18: 19/19 |
| Contrato SDK .NET | `IEntitlementsClock` + `OverrideClock` (sólo BCL) para probar expiración real; 5 tests nuevos: clamp de TTL observado con reloj fijo (600 s → 60 s), TTL 0 deshabilita caché, kill switch nunca servido de caché, fail-closed ante 503 y ante timeout sin cachear | SDK .NET unit tests: 13/13 |

Resultados de la verificación de este PR (local, misma matriz que CI):

- `dotnet build NexoLaboral.slnx -c Release -warnaserror`: 0 warnings, 0 errores.
- Unit tests plataforma: 30/30.
- SDK .NET unit tests: 13/13.
- Integration tests contra PostgreSQL 18 (Docker, `scripts/test-integration.sh`): 19/19.
- `dotnet format --verify-no-changes`: sin cambios.
- OpenAPI (Redocly 1.34.4): válida (6 warnings preexistentes, 0 errores).
- `docker compose -f deploy/compose.stage.yml config --quiet`: válido.
- Dashboard: `tsc` + `vite build` OK; Vitest 10/10.
- SDK TypeScript: Vitest 7/7.

## Pendientes y riesgos aceptados

1. **KnownProxies sigue siendo estático y manual.** La IP de Caddy se copia a mano a
   `PLATFORM_KNOWN_PROXIES` tras `docker inspect`; si la IP del contenedor cambia (recreación de
   la red), hay que actualizar `.env` y recrear `platform-api`. Un mecanismo dinámico (DNS de
   compose + resolución por nombre) requeriría otro diseño; el comportamiento por defecto sin
   configurar sigue siendo seguro (partición por IP del socket, no falseable).
2. **`trusted_proxies private_ranges` en el Caddyfile es documental.** Caddy no recibe hoy
   tráfico de un TLS terminator delante; la directiva deja explícito el rango que se confiaría si
   existiera. No cambia lo que la API considera confiable: eso lo gobierna exclusivamente
   `ForwardedHeaders:KnownProxies`.
3. **La validación del pase de IP real en stage es un procedimiento manual.** Los pasos del
   README (resolver IP de Caddy, configurar `PLATFORM_KNOWN_PROXIES`, verificar que un
   `X-Forwarded-For` falsificado no cambia la partición) no están automatizados; automatizarlos
   requiere un entorno compose efímero en CI, fuera del alcance de F0.5.
4. **El test de orden inserta filas de auditoría por SQL directo.** Igual que en F0.4, usa la
   conexión `platform_migrator` (`PLATFORM_TEST_MIGRATOR_CONNECTION`, sólo tests) porque la tabla
   es append-only. Es manipulación de datos de prueba acotada al correlation id del test, no un
   flujo de producción.
5. **El clamp de TTL del SDK .NET se prueba con reloj inyectado, no con tiempo real.**
   `OverrideClock` existe para tests; en producción el reloj es el del sistema. Un test con
   espera real de 61 s sería lento y frágil; el contrato (TTL ≤ 60 s) queda verificado por
   observación del comportamiento de expiración.
6. **El SDK .NET sigue sin reintentar ante 429 ni distinguir cancelación del llamador.** Heredado
   de F0.4: la app decide el reintento; timeout y cancelación producen el mismo fail-closed.
7. **CI aún no ejecuta SDK .NET, SDK TS ni Redocly como jobs separados.** La matriz completa se
   corrió localmente para este PR; formalizarla en `.github/workflows/ci.yml` es un pendiente
   explícito (los jobs actuales cubren build/unit/format, integration, migrations, dashboard y
   compose config).
8. **Sin proxy configurado, la partición por IP agrupa a todos los clientes.** Igual que en F0.4:
   comportamiento seguro pero grueso; configurar `PLATFORM_KNOWN_PROXIES` restaura la
   granularidad por cliente.
9. **Sin índice dedicado para el cursor compuesto.** Pendiente de F0.4, sigue abierto: para
   volúmenes grandes conviene `(occurred_at DESC, id DESC)`; migración futura no bloqueante.
10. **El dashboard sigue autenticando con operator token pegado a mano.** El pase a OIDC/sesión
    (ADR-001) no cambia en F0.5; el borde sólo garantiza que la IP real llegue a las particiones
    de rate limiting.
