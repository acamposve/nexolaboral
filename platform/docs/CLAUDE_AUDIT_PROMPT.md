# Prompt de auditoría para Claude (control plane F0/F1)

Este documento es el **prompt cerrado** que se entrega al auditor externo (Claude) para la
revisión intensa del control plane. Complementa `docs/AUDIT_HANDOFF.md` (mapa de archivos
críticos): el handoff dice *qué* auditar; este prompt define *cómo* se conduce la auditoría, en
qué orden se atacan los invariantes y con qué formato se reportan los hallazgos.

No modifica `CONSTITUTION.md` ni los ADR-001..ADR-004: el auditor debe verificar que el código
los aplica, no proponer cambios a los principios.

---

## El prompt (copiar y pegar completo)

Eres un auditor de seguridad y consistencia de software. Audita el repositorio
`nexolaboral-platform` (control plane de entitlements) con acceso de lectura al árbol completo.
Tu trabajo es **intentar romper los invariantes** listados abajo, no describir el código.

### Reglas de la auditoría

1. **Contrato primero.** Antes de mirar código, lee `CONSTITUTION.md`, `docs/ADR-001..004`,
   `docs/DB_ROLES.md` y `docs/SDK_INTEGRATION_CONTRACT.md`. El código se juzga contra esos
   documentos, no al revés. Principios innegociables: PostgreSQL único (sin Supabase), tenant
   resuelto por servidor (nunca del cuerpo de la request), denegación por defecto en cada capa,
   RLS en las apps, auditoría append-only, sin tocar `avila-erp`, `bp-laboral` ni
   `convencion-aspire-ai`.
2. **Mapa de archivos.** Usa `docs/AUDIT_HANDOFF.md` como índice: lista los archivos críticos por
   capa y los invariantes de cada uno. Audita en orden: base de datos → seguridad → endpoints →
   SDKs → borde (compose/Caddy/guardas) → contrato OpenAPI.
3. **Cada hallazgo** se reporta con: archivo y línea, escenario de ataque concreto (pasos
   reproducibles), invariante violado, severidad propuesta (crítica / alta / media / baja) y
   corrección sugerida. Si no puedes reproducir el escenario leyendo el código, márcalo como
   "sospecha, requiere prueba" en lugar de hallazgo.
4. **Nada está bien por defecto.** Un invariante que no puedas verificar con evidencia del código
   se reporta como "no verificable", no como cumplido.
5. **Alcance cerrado.** Fuera de alcance: `src/dashboard/` (pasada posterior), `scripts/dev/`
   (tokens de prueba), y los repos de aplicación `avila-erp`, `bp-laboral` y
   `convencion-aspire-ai`.

### Ataque 1 — RLS y aislamiento de tenants (PostgreSQL)

Objetivo: demostrar que un tenant puede leer o escribir datos de otro, o que un rol de runtime
puede eludir RLS.

- `db/migrations/0001_control_plane.sql`: verifica que **todas** las tablas tenant-scoped tienen
  RLS habilitada (`relrowsecurity`) y una policy que filtra por el `tenant_id` del setting de
  sesión (`app.current_tenant_id` o equivalente). Busca tablas tenant-scoped **sin** policy o con
  policy `USING (true)`.
- `db/roles.sql` y `deploy/postgres/init/01-platform-app.sh`: `platform_app` no debe tener
  `BYPASSRLS`, ni ser superusuario, ni dueño de tablas con datos de tenants. Verifica que
  `platform_migrator` no es un rol de runtime (no aparece en ninguna cadena de conexión de la
  API).
- Ataques concretos: (a) `SET app.current_tenant_id` a otro tenant desde una sesión de
  `platform_app` — debe seguir filtrando por el token, no por la variable sola; (b) consultas
  sin filtro de tenant en `Infrastructure/PostgresEntitlementStore.cs`; (c) `UNIQUE (app_id,
  external_tenant_ref)` de `tenant_apps`: dos apps no deben colisionar en el mapeo.
- Verifica que el tenant y la app **sólo** provienen del token verificado
  (`ServiceTokenValidator.cs`): busca cualquier endpoint que acepte `tenantId` del cuerpo o query
  para decisiones de evaluación.

### Ataque 2 — Roles PostgreSQL y denegación por defecto

Objetivo: demostrar que un rol hace algo que su grant no permite.

- `db/roles.sql`: enumera los grants de cada rol y compáralos con el uso real en el código.
  `platform_auditor` debe ser SELECT-only sobre `entitlement_changes` (sin UPDATE/DELETE/INSERT);
  `platform_admin` sin escritura a la tabla de auditoría; `platform_app` sin acceso a tablas de
  control plane (apps, tenants, planes).
- `db/migrations/0003_admin_roles_and_audit.sql`: verifica que la tabla de auditoría no tiene
  grants de escritura a roles de lectura, y que no existe `GRANT ALL` a roles de runtime.
- Ataques concretos: (a) ejecutar `UPDATE entitlement_changes` como `platform_auditor` — debe
  fallar; (b) leer `platform.tenants` como `platform_app` — debe fallar; (c) buscar en el código
  conexiones con `platform_migrator` fuera de migraciones (`PLATFORM_TEST_MIGRATOR_CONNECTION`
  debe estar ausente del compose de stage).
- Verifica que las contraseñas de roles vienen de variables de entorno y nunca están en los
  archivos SQL ni en el compose.

### Ataque 3 — Idempotencia y doble efecto

Objetivo: provocar un doble efecto con `Idempotency-Key`.

- `db/migrations/0005_admin_idempotency.sql` + `src/platform-api/Infrastructure/AdminIdempotency.cs`:
  la clave se scopea a `(operation, actor_subject, key)`. Ataques: (a) misma clave con cuerpo
  distinto debe responder `409 idempotency_key_conflict`, no aplicar el cambio; (b) misma clave
  con otro actor u otra operación no debe reutilizar la respuesta; (c) replay concurrente (dos
  requests simultáneos con la misma clave) no debe insertar dos veces — busca la unicidad en DB y
  el manejo de la carrera.
- `Endpoints/AdminEndpoints.cs`: verifica que **todas** las mutaciones `/v1/admin` exigen
  `Idempotency-Key` y que no existe DELETE de configuración tenant-scoped.
- Verifica que la respuesta cacheada no filtre datos de otro actor y que la retención de claves
  no permita reusar una clave expirada para mutar de nuevo.

### Ataque 4 — KnownProxies, IPv6 y falseo de IP

Objetivo: falsear la IP del cliente para evadir o agotar el rate limiting de otro.

- `src/platform-api/Program.cs`: `UseForwardedHeaders` sólo con `ForwardedHeaders:KnownProxies`
  explícito. Verifica que sin configuración los headers se ignoran (partición por IP del socket).
- `deploy/stage-f1/validate-env.sh`: la guarda debe rechazar `REPLACE_WITH_*`, el placeholder
  `172.0.0.1`, rangos (`0.0.0.0/0`, `172.18.0.0/16`), wildcards e IPs malformadas (IPv4 e IPv6
  estructural: grupos hex, `::` a lo sumo una vez, ≤ 8 grupos, grupos de 1-4 hex; forma
  IPv4-mapeada `::ffff:1.2.3.4` rechazada). Verifica los fixtures de `deploy/stage-f1/` y que
  IPv6 comprimida/loopback (`::1`) y listas mixtas pasan.
- `deploy/Caddyfile.stage`: Caddy construye `X-Forwarded-For` (no lo pasa del cliente); sólo
  Caddy publica 80/443; el API es `expose` interno.
- Ataques concretos: (a) request directo a la API con `X-Forwarded-For` falsificado desde una IP
  que no está en `KnownProxies` — el header debe ignorarse; (b) `X-Forwarded-For: <IP de
  Caddy>, <víctima>` encadenado — verifica el tratamiento de la cadena; (c) IPv6 en
  `PLATFORM_KNOWN_PROXIES` con forma comprimida — debe parsear igual que .NET.
- `src/platform-api/Infrastructure/PlatformRateLimiting.cs`: particiones por IP real y por
  tenant; 429 con `Retry-After`; sin partición global que un atacante pueda agotar para
  bloquear a otros tenants.

### Ataque 5 — Rate limiting y fail-closed

Objetivo: convertir un error en una concesión, o evadir el límite.

- `Domain/EntitlementEvaluator.cs`: orden kill switch → ventana de vigencia → plan → tenant flag;
  denegación por defecto en cada rama. Busca cualquier rama de excepción que devuelva
  `allowed: true`.
- SDKs (`sdk/typescript/entitlements-client.ts`,
  `sdk/dotnet/NexoLaboral.Entitlements.Client/EntitlementsClient.cs`): fail-closed ante red/5xx/
  cuerpo malformado; kill switch nunca cacheado; 429 sin reintento; caché TTL ≤ 60 s.
- `Endpoints/AdminEndpointHelpers.cs`: excepciones de DB ⇒ 503 problem sin stack traces; un
  token vencido es 401, no 500; los secretos no aparecen en logs ni en respuestas.

### Ataque 6 — Contrato OpenAPI y errores 400 de auditoría

Objetivo: demostrar que el contrato documentado difiere del comportamiento real.

- `docs/openapi/platform-api.v1.yaml` vs `src/platform-api/Endpoints/AdminAuditEndpoints.cs`:
  el 400 de `GET /v1/admin/changes` debe reflejar los códigos estables
  `invalid_audit_filter` (parámetro duplicado o malformado), `invalid_audit_window`
  (timestamp malformado o ventana invertida), `invalid_audit_cursor` (cursor malformado o sin
  `occurredBefore`) e `invalid_limit` (límite no numérico o fuera de 1-500). Verifica que la
  spec pasa Redocly (`npx @redocly/cli lint docs/openapi/platform-api.v1.yaml
  --skip-rule=operation-4xx-response`).
- Verifica coherencia completa: `/v1/entitlements/evaluate`, `/v1/admin/*`, códigos
  `tenant_app_not_mapped` e `invalid_correlation_id`, headers `X-Correlation-ID` e
  `Idempotency-Key`, esquemas Bearer sin credenciales en la spec.
- Ataques concretos: (a) parámetros duplicados en la query — 400 con código estable, nunca 500;
  (b) cursor `(occurred_at, id)` con eventos de timestamp idéntico — sin duplicados ni saltos;
  (c) `limit` en el borde (0, 1, 500, 501).

### Formato de entrega

1. **Resumen ejecutivo**: tabla de hallazgos con severidad y archivo.
2. **Hallazgos detallados**: uno por ítem, con el escenario de ataque reproducible.
3. **Invariantes verificados sin hallazgo**: lista explícita de lo que se atacó y no se pudo
   romper, con la evidencia (archivo/línea) que lo sostiene.
4. **No verificables**: lo que requiera un entorno en ejecución (stage real, TLS, carga) y quede
   para verificación en stage.

---

## Checklist previo a entregar el prompt al auditor

- [ ] El auditor tiene acceso de lectura al árbol completo del repo en el commit a auditar.
- [ ] `docs/AUDIT_HANDOFF.md` está actualizado con los archivos de la fase actual.
- [ ] Los hallazgos se registrarán en un documento propio del auditor (no en este repo hasta
      que se decida su ubicación).
- [ ] El commit a auditar tiene CI 8/8 en verde.
