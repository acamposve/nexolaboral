# F0.1 — Catálogos, administración, auditoría y dashboard

**Fecha:** 2026-12-27  
**Rama:** `feat/f0-catalogs-audit-and-dashboard-shell` (PR #3)  
**Alcance:** follow-up de F0; no autoriza producción, datos reales ni integración con las apps.

> **Follow-up:** F0.2 (PR #4) agrega idempotencia en mutaciones, correlación estricta, edición
> administrativa/auditoría en el dashboard y el contrato OIDC/sesión. Ver
> [F0_2_RISKS_AND_LIMITATIONS.md](F0_2_RISKS_AND_LIMITATIONS.md).

---

## 1. Resumen

F0.1 agrega al control plane:

- seed idempotente y endpoints de lectura de catálogos;
- API administrativa mínima con operator token y scopes;
- writer de auditoría append-only en la misma transacción que el cambio;
- roles PostgreSQL separados para lectura, escritura y auditoría;
- dashboard React/Vite que consume sólo el Platform API;
- compose de stage con el dashboard detrás de Caddy.

La autenticación administrativa sigue siendo un puente temporal (`op1.*`). No se implementó OIDC ni
se tocaron los repositorios de Ávila, BP Laboral o Convenciones.

## 2. Verificado y ejecutado

| Verificación | Resultado |
|---|---|
| `dotnet restore` / `dotnet build NexoLaboral.slnx -c Release` | Correcto, 0 warnings, 0 errores |
| Unit tests (`Category!=Integration`) | **30** pasaron |
| Integration tests HTTP contra PostgreSQL 18 con roles reales | **10** pasaron |
| Dashboard `npm run build` | Correcto |
| Dashboard `npm test` (Vitest) | **3** pasaron |
| `dotnet format --verify-no-changes` | Sin cambios pendientes |
| Migraciones 0001–0004 desde cero | Aplicadas; seed: 4 países, 4 monedas, 24 estados, 36 municipios |
| `scripts/test-integration.sh` | Contenedor PostgreSQL 18 nuevo, roles y tests en verde |
| `docker compose config` | Válido |
| Build de `platform-api` y `platform-dashboard` | Correcto |
| Stack Compose con Postgres + API + dashboard + Caddy | Arrancó; `/health`, `/dashboard/` y assets responden |
| Operación administrativa real vía Caddy | Plan, feature, tenant, mapeo, entitlement y flag creados; features view y auditoría correctas |
| Browser E2E con Chrome headless | Shell renderizado, tenant/feature cargados, toggle cambió, sin errores de consola/red |
| RLS | `platform_app` sin GUC ve 0 filas; con GUC sólo el tenant elegido |
| Roles | `platform_app` no puede insertar; `platform_admin` no puede actualizar auditoría |
| OpenAPI | Validado con `openapi-spec-validator` (22 paths, 32 schemas) |

El browser E2E se ejecutó manualmente contra el compose local, con un operator token real emitido
por `scripts/dev/mint-operator-token.py` y datos sintéticos. No quedó como test de CI para no
incorporar Chrome/Playwright al pipeline en esta fase.

## 3. No probado ni ejecutado

| Área | Estado |
|---|---|
| OIDC propio, login de usuario final, MFA, sesiones y `account_links` | **No implementado** |
| Revocación/rotación automática de operator tokens; emisión centralizada | **No implementado** |
| Rate limiting o bloqueo de fuerza bruta para tokens | **No implementado** |
| UI para crear/editar tenants, mapeos, planes, features y entitlements | **No implementada**; existe API |
| Panel de auditoría en el dashboard | **No implementado** |
| Cobertura de navegadores, accesibilidad y revisión visual del dashboard | **No ejecutada** más allá de Chrome headless y build/tests de formato |
| TLS con dominio real | **No probado**; el compose se probó en HTTP `:80` |
| Backup/restore, HA, capacidad, carga y SLO | **No ejecutado** |
| Migración de datos reales ni retiro de Supabase | **No ejecutado** |
| RLS de BP Laboral y `tenant_id`/multi-company de Convenciones | **No ejecutado** |
| Almacenamiento documental por app y catálogo completo de países/ciudades | **No implementado** |
| Catálogos: censo completo | **No**; el seed es una curaduría inicial (4 países, 4 monedas, 24 estados de Venezuela y 36 municipios de tres estados) |
| Integración de las apps con el control plane | **No ejecutada** |
| Paginación por cursor, idempotencia de escrituras y deduplicación de reintentos | **No implementado** |
| CI de GitHub Actions con los nuevos jobs | 5 jobs en verde en el run `52119549161` (commit funcional `c143043`) |
| Datos reales, PII o credenciales de clientes | **No utilizados** |

## 4. Modelo de roles y permisos

Ver [docs/DB_ROLES.md](DB_ROLES.md). Resumen:

- `platform_app`: `SELECT` only, RLS por `app.tenant_id`. Sigue siendo el rol de evaluación y
  catálogos; no se amplió a escritura.
- `platform_admin`: DML del control plane y `INSERT` de auditoría mediante
  `platform_audit_writer`; RLS cross-tenant por `current_user`; sin DDL y sin `BYPASSRLS`.
- `platform_audit_writer`: grant group sin login; sólo `INSERT` en auditoría.
- `platform_auditor`: `SELECT` de auditoría y de `tenants`/`apps` para el endpoint de lectura.
- `platform_migrator`: dueño/DDL; no es usado por la API.

En el compose de stage el migrador sigue siendo el usuario bootstrap/superusuario de PostgreSQL.
Es una concesión de stage que debe reemplazarse por un owner/migrador no superusuario antes de
producción.

## 5. Autenticación administrativa temporal

- Token `op1.*` HMAC-SHA256 con payload `sub`, `scp`, `iat`, `exp`, `jti`.
- Secreto único en `Platform:OperatorTokens:Secret`; sin rotación automática.
- Scopes emitidos manualmente: `platform.admin` y `platform.audit.read`.
- El token no se persiste en el navegador; el dashboard lo mantiene en memoria y lo pierde al
  recargar.
- El token de servicio de una app (`v1.*`) no sirve para administración, y el operator token no
  sirve para `/v1/entitlements/evaluate` (políticas de tipo de token).
- Un operator token con `platform.admin` es **cross-tenant**; no existe aún un token acotado a un
  tenant. Debe tratarse como credencial de máximo privilegio.

## 6. Riesgos residuales

| Riesgo | Impacto | Mitigación actual / siguiente |
|---|---|---|
| Robo de operator token admin | Cambios en cualquier tenant hasta expiración | TTL corto, secreto de alta entropía, no persistir en browser; OIDC + MFA + rotación pendientes |
| Operator token cross-tenant | Un operador comprometido afecta a todos los tenants | Scope único de plataforma; revisar auditoría; futuro scope por tenant |
| Sin idempotencia de escrituras | Un reintento puede duplicar un alta o repetir un cambio | `correlation_id` identifica la operación; no es idempotency key. Añadir `Idempotency-Key` en la próxima fase |
| Auditoría sin actor_user_id | No se vincula a una identidad OIDC | `actor_subject` es el operador temporal; se migrará al `sub` de OIDC |
| Sin rate limiting | Fuerza bruta/abuso de tokens | Pendiente en gateway/API; el borde sólo tiene cabeceras |
| Seed parcial de catálogos | Apps pueden necesitar países/estados/municipios no cargados | Curaduría y API de escritura/importación posterior; no inventar datos |
| Migración de roles en volumen existente | El init script no se re-ejecuta | Documentado: otorgar `LOGIN`/contraseña manualmente o recrear el stage |
| Stage con migrador superusuario | Mayor impacto si se compromete el host | Mantener fuera de runtime; separar owner/migrador en producción |
| Dashboard sin MUI/design system | Deuda visual y de componentes | MVP deliberadamente mínimo; ADR de UI pendiente |
| CI de integración usa Docker efímero | No prueba el compose completo, pero sí los roles y la API | Tests de compose/stack y browser E2E quedan manuales por ahora |

## 7. Condiciones para la siguiente fase

1. Aprobar ADR-001…ADR-004 y el modelo de roles de F0.1.
2. Reemplazar `op1.*` por OIDC y retirar secretos HMAC.
3. Implementar UI de administración (tenants, mapeos, planes, features, entitlements) o al menos
   las pantallas de mayor riesgo.
4. Añadir idempotencia y rate limiting; definir scope por tenant si el producto lo exige.
5. Completar curaduría de catálogos y documentar la fuente.
6. Implementar RLS de BP Laboral, decisión multi-company de Convenciones y migración de Supabase.
7. Añadir backup/restore, TLS real y observabilidad antes de producción.
8. Revisar y aprobar el PR #3; **no se ha mergeado ni aprobado por el agente**.
