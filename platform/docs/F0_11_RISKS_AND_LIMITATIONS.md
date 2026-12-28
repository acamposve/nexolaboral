# F0.11 — Riesgos y limitaciones (remediación de auditoría Claude)

Estado: rama `fix/f1-claude-audit-remediation`, PR #13 hacia `main` en el repositorio exacto
`acamposve/nexolaboral-platform`. Remedia los hallazgos H-01..H-09 de la auditoría Claude sobre el
commit `07803ea` (PR #12). No modifica `CONSTITUTION.md` ni ADR-001..ADR-004, y no toca
`avila-erp`, `bp-laboral` ni `convencion-aspire-ai`.

## Qué se implementó y verificó

| Área | Implementación | Verificación |
|---|---|---|
| H-01 Forwarded headers | `Program.cs` configura `ForwardedHeadersOptions` antes de `builder.Build()`, limpia `KnownProxies`/`KnownIPNetworks`, falla el arranque con `CONFIG_FORWARDED_HEADERS_INVALID` si una entrada no es una IP explícita y aplica `UseForwardedHeaders()` sólo si hay proxies | 3 tests de integración: proxy confiable cambia la partición, emisor no confiable ignora `X-Forwarded-For`, entrada inválida falla el arranque |
| H-02 Caché SDK multi-tenant | TypeScript y .NET construyen la clave de caché con `(app, tenant)` del payload del token vigente + capability; si el payload no se puede leer usan el token completo como scope | Tests TS (2 tenants, 2 apps) y .NET (2 tenants, 2 apps) |
| H-03 Feature definitions por app | `PostgresEntitlementStore` filtra `feature_definitions` por la app del token, detecta `feature_app_mismatch` y evalúa kill switches de app contra la app dueña de la capability | Test de integración con token `avila` y capability `bplaboral`; kill switch `avila` no la corta, kill switch `bplaboral` sí |
| H-04 Kill switch y `source` | El API devuelve `source`; OpenAPI lo exige; los SDKs no cachean si `source == "kill_switch"` o `reason == "kill_switch_active"` | Tests TS/.NET del caso sólo-`reason`; tests del evaluador para `source`; OpenAPI actualizado |
| H-05 `/v1/admin*` en el borde | Caddy `remote_ip` con `PLATFORM_ADMIN_ALLOWED_IPS` (default loopback, fail-closed) en un `handle @admin`; compose y plantillas actualizados | `caddy validate` local con defaults y allowlist personalizada; `docker compose config --quiet` |
| H-06 `validate_ipv6` | Rechaza `::`, `:` simple en extremos, `:::` y conteos erróneos con `::`; acepta `1:2:3:4:5:6:7::`; mantiene el rechazo de IPv4-mapeada | `validate-env.sh --self-test`: 31 fixtures; activo en CI |
| H-07 OpenAPI | `429` y `500` en endpoints protegidos, `ErrorCode` con los códigos estables, descripciones de `400`/`403`/`409`/`503`, `source` y `feature_app_mismatch` | Redocly 1.34.4 (`--skip-rule=operation-4xx-response`): válida, 2 warnings cosméticos preexistentes |
| H-08 Errores no transitorios | `DatabaseFailures` separa transitorios (`503 database_unavailable`) de no transitorios, incluido SQLSTATE `42501` (`500 internal_error`), con log sin detalle SQL al cliente | Tests unitarios de `42501`, `42P01` y SQLSTATE transitorios |
| H-09 Rate limiting | Respeta `RateLimiting:Enabled`; agrega `UnauthenticatedPermitLimit/Window` y partición por IP para el camino anónimo/401 ejecutando el rate limiter antes de autorización | Tests de integración: burst 401 por IP y `Enabled=false` sin rechazos |
| Discrepancias, roles y CI | `docs/DB_ROLES.md` actualizado (retención, cursor keyset, `platform.tenants`/GUC); `docs/CLAUDE_AUDIT_FINDINGS.md` con hallazgos y aceptados/diferidos; self-test integrado en `compose-config` | Revisión de documentos y CI |

## Matriz local (misma que CI, HEAD final de la rama)

- `dotnet build NexoLaboral.slnx -c Release -warnaserror`: 0 warnings, 0 errores.
- `dotnet format NexoLaboral.slnx --verify-no-changes`: sin cambios.
- Unit tests plataforma: 37/37.
- SDK .NET unit tests: 16/16.
- Integration tests PostgreSQL 18 (Docker): 28/28.
- OpenAPI (Redocly 1.34.4, `--skip-rule=operation-4xx-response`): válida (2 warnings cosméticos
  preexistentes: `info-license`, `no-server-example.com`).
- `docker compose -f deploy/compose.stage.yml config --quiet`: válido.
- `caddy validate` local (Caddy 2.8.4, default y allowlist personalizada): válido.
- Dashboard: `npm ci`, `npm run build` y `npm test` OK; Vitest 10/10.
- SDK TypeScript: `npm ci`, `tsc --noEmit` y Vitest OK; 10/10.
- `bash deploy/stage-f1/validate-env.sh --self-test`: 31/31 fixtures de IP.
- Árbol de trabajo: no existía el directorio vacío `deploy/Caddyfile.stage;C` (se verificó su
  ausencia); no hay directorios vacíos sin trackear y no hay restos de `.coda/` trackeados ni en
  el diff.

CI del PR #13: **8/8 jobs success** en el run
[#52398659743](https://github.com/acamposve/nexolaboral-platform/actions/runs/52398659743) sobre el
commit de código `dbd2c08` (build+unit, integration PG18, migrations, dashboard, SDK .NET, SDK TS,
Redocly, compose config + self-test). El commit de cierre de documentación no cambia código y
re-ejecuta la misma matriz.

## Pendientes y riesgos aceptados

1. **Allowlist de admin en Caddy (H-05).** El default es loopback; para usar `/v1/admin*` o el
   dashboard desde Internet hay que configurar la IP de egreso del operador en
   `PLATFORM_ADMIN_ALLOWED_IPS`. Es intencional (fail-closed). La verificación con un borde real y
   TLS sigue en el checklist de stage; Caddy usa el IP real de la conexión, no `X-Forwarded-For`.
2. **Scope de caché de los SDK (H-02).** El payload del service token se usa sin verificar su firma
   sólo como partición local de caché. La autenticación sigue siendo responsabilidad del API. Si el
   payload no es legible, el token completo como scope evita compartir decisiones; la rotación de
   token del mismo `(app, tenant)` conserva la caché.
3. **Stubs generados (H-04).** No hay pipeline de generación de clientes desde OpenAPI; los SDKs se
   alinean manualmente y los tests cubren `source`, `reason`, kill switch y fail-closed. Generar
   stubs desde la spec queda diferido a F1/F2.
4. **Errores no transitorios (H-08).** Ahora se reportan como `500 internal_error` (incluido
   `42501`), no como `503`. Requieren alerta/monitoreo propio; un cliente no debe reintentar 500
   como si fuera una caída transitoria. El detalle SQL no se expone.
5. **`platform.tenants` y GUC (roles).** `platform.tenants` es global y `platform_app` conserva
   `SELECT` sobre ella porque la evaluación necesita `status`/`plan_code`. La identidad sale del
   token verificado; la GUC y los filtros de consulta son defensa en profundidad. Una credencial
   `platform_app` comprometida podría fijar la GUC y leer filas tenant-scoped: el secreto del rol,
   el borde de API y la red son controles obligatorios. No se agrega RLS a `platform.tenants`.
6. **Rate limiting en memoria (heredado de F0.3).** Las particiones viven en el proceso; con
   réplicas el límite efectivo se multiplica. El límite de 401 por IP también es en memoria. La
   ventana es fija y los SDKs no reintentan 429. Escalar horizontalmente requeriría un store
   distribuido y un ADR.
7. **Tráfico autenticado sin política de grupo (H-09).** Catálogos y otros endpoints autenticados
   siguen sin partición específica; el limitador global sólo cubre el camino anónimo/401. El
   comportamiento previo para tráfico autenticado se mantiene.
8. **Ejemplos OpenAPI estáticos (heredado de F0.10).** Los ejemplos de error no se validan contra la
   implementación en CI; la coherencia se sostiene con tests de integración y revisión.
9. **Verificación de stage real (heredada).** TLS real, allowlist de admin desde el borde, pase de
   IP real y restore/backup no se prueban en este PR local; el compose y Caddy se validan
   estáticamente y con el contenedor de Caddy.
10. **Los repositorios de aplicación siguen fuera de alcance.** `avila-erp`, `bp-laboral` y
    `convencion-aspire-ai` no se tocan; la integración de SDKs y la adopción de la allowlist de
    admin en stage son pasos posteriores.
