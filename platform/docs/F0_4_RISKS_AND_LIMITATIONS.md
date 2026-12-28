# F0.4 — Riesgos y limitaciones

Estado: verificado en el PR #6 (`feat/f0-4-cursor-hardening-and-dotnet-sdk`). Registra qué se
probó, qué queda pendiente y qué riesgos acepta la fase F0.4.

## Qué se implementó y verificó

| Área | Implementación | Verificación |
|---|---|---|
| Cursor de auditoría determinista | Cursor compuesto `(occurred_at, id)` en `PlatformAuditReader.ListAsync` (keyset pagination); el endpoint `/v1/admin/changes` acepta `cursorId` (requiere `occurredBefore`, 400 `invalid_audit_cursor` si falta); el dashboard pagina con `cursorId` | Integration test `Audit_pagination_with_same_timestamp_events_is_deterministic`: 5 eventos forzados al mismo `occurred_at`, paginados de a 2 — sin duplicados ni saltos, 5 ids únicos en 3 páginas |
| ForwardedHeaders/KnownProxies | `UseForwardedHeaders` sólo si `ForwardedHeaders:KnownProxies` está configurado; `X-Forwarded-For`/`X-Forwarded-Proto` procesados; las particiones de rate limiting por IP usan la IP real del cliente | Documentado en `deploy/README.md` y `deploy/.env.example` (`PLATFORM_KNOWN_PROXIES`); compose expone `ForwardedHeaders__KnownProxies`. Sin proxy configurado, la partición usa la IP del socket (no falseable, agrupa clientes) |
| SDK .NET | `sdk/dotnet/NexoLaboral.Entitlements.Client` (net10.0, sólo BCL): caché TTL ≤ 60 s clampeada, fail-closed sin cachear errores, kill switch nunca cacheado, `X-Correlation-ID` por request, Bearer por llamada (rotación) | 8 tests unitarios con `DelegatingHandler` stub: caché, fail-closed (red/5xx/cuerpo malformado), kill switch, headers, clamp de TTL, ClearCache |

Resultados de la verificación de este PR:

- `dotnet build` Release: 0 warnings, 0 errores.
- Unit tests plataforma: 30/30.
- SDK .NET unit tests: 8/8.
- Integration tests contra PostgreSQL 18 (Docker): 17/17 (incluye el nuevo test del cursor
  determinista con 5 eventos al mismo timestamp).
- `dotnet format --verify-no-changes`: sin cambios.
- OpenAPI (Redocly): válida.
- `docker compose -f deploy/compose.stage.yml config`: válido con variables provistas.
- Dashboard: `tsc` + `vite build` OK; Vitest 10/10 (5 tests nuevos del cursor compuesto).

## Pendientes y riesgos aceptados

1. **`cursorId` sin índice dedicado.** El filtro compuesto `(occurred_at, id)` se resuelve con el
   índice existente de `occurred_at`; para volúmenes grandes conviene un índice
   `(occurred_at DESC, id DESC)` explícito. Migración futura, no bloqueante para F0.
2. **`cursorId` no validado contra `occurredBefore` en profundidad.** El API confía en que el
   cliente envía el par correcto; un par inconsistente simplemente produce una página vacía o
   desplazada, nunca datos de otra ventana (el filtro de ventana sigue aplicando).
3. **KnownProxies es estático.** Las IPs de confianza se leen al arranque; cambiar la IP del
   contenedor de Caddy requiere reinicio de la API. En un droplet de un solo host con redes
   compose estables es aceptable; un descubrimiento dinámico requeriría otro mecanismo.
4. **Sin proxy configurado, la partición por IP agrupa a todos los clientes.** Comportamiento
   seguro (no falseable) pero grueso: todos los clientes detrás de Caddy comparten presupuesto.
   Configurar `PLATFORM_KNOWN_PROXIES` en stage restaura la granularidad por cliente.
5. **El SDK .NET no cachea por (app, tenant).** La caché es por capability en la instancia del
   cliente; una app que evalúa para varios tenants debe instanciar un cliente por tenant (o
   extender la clave de caché). El contrato lo documenta; el cliente TypeScript tiene la misma
   limitación.
6. **El SDK .NET no reintenta ante 429.** Igual que el TypeScript: el API ya aplicó su política;
   la app decide. Un reintento automático con `Retry-After` es una mejora futura.
7. **El test del cursor inserta filas de auditoría por SQL directo.** La tabla es append-only
   (UPDATE bloqueado por trigger incluso para el migrador), así que el test inserta 5 filas con el
   mismo `occurred_at` usando la conexión `platform_migrator` (expuesta como
   `PLATFORM_TEST_MIGRATOR_CONNECTION` sólo para tests). Es una manipulación de datos de prueba,
   no un flujo de producción, y está acotada al correlation id del test.
8. **El timeout del SDK .NET no distingue cancelación del llamador.** Un `TaskCanceledException`
   por timeout y por cancelación del caller producen el mismo fail-closed. Aceptable: ambos
   significan "sin respuesta a tiempo".
9. **`ForwardedHeaders` no se aplica en Development sin configurar.** Coherente con el resto: en
   local no hay proxy. Si se prueba detrás de un proxy local, hay que setear `KnownProxies`.
10. **El SDK .NET es de referencia, no un paquete publicado.** Sin registry ni versionado
    semántico; las apps lo referencian por proyecto o copian el fuente. Publicarlo a NuGet es una
    decisión posterior.
