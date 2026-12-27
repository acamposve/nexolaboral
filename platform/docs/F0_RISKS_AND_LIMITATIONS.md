# F0 — Riesgos, límites y evidencia de verificación

**Fecha:** 2026-12-27
**Rama:** `feat/f0-foundation-and-adrs` (PR #2)
**Alcance:** fundación del control plane y de los ADR; no autoriza producción ni datos reales.

> **Follow-up:** la extensión F0.1 (PR #3) agrega catálogos, administración, auditoría y dashboard.
> Su evidencia y límites están en [F0_1_RISKS_AND_LIMITATIONS.md](F0_1_RISKS_AND_LIMITATIONS.md).
> Este documento conserva el estado histórico de F0 al cerrar el PR #2.

---

## 1. Resumen

F0 entrega PostgreSQL 18 como único almacén, un control plane mínimo con RLS, una API de
salud/versión/evaluación de entitlements, cuatro ADR fundacionales y un compose de stage limitado a
la plataforma. La evaluación se apoya en un service token HMAC temporal (ADR-001); **no hay OIDC,
login de usuario, dashboard, gateway ni integración con las aplicaciones** todavía.

La dirección es deliberada: primero se fija el contrato y la evidencia; la identidad y la UI se
implementan en fases posteriores, cuando existan los ADR aprobados y la base de pruebas esté lista.

## 2. Verificado y ejecutado

| Verificación | Resultado |
|---|---|
| `dotnet restore` / `dotnet build NexoLaboral.slnx -c Release` | Correcto, 0 warnings, 0 errores |
| `dotnet test NexoLaboral.slnx -c Release` | **23 tests pasaron**, 0 fallaron, 0 saltados |
| Cobertura de la lógica de evaluación | Unit tests de precedencia, expiración, kill switch, flag override y fail-closed |
| Cobertura del token de servicio | Unit tests de firma, expiración, app desconocida, vida máxima, token futuro y formato |
| `dotnet format --verify-no-changes` | Sin cambios pendientes |
| `docker compose config` | Configuración válida |
| Build de imagen `platform-api` | Correcto; runtime no-root; arranque con `appsettings.json` legible |
| Migraciones 0001 y 0002 en PostgreSQL 18.7 | Aplicadas desde cero; 16 tablas del esquema `platform`; 3 apps semilla |
| `platform_app` sin superusuario ni `BYPASSRLS` | Confirmado |
| RLS sin `app.tenant_id` | `tenant_entitlements` devolvió **0 filas** |
| RLS con `app.tenant_id` de tenant A y B | Sólo filas del tenant elegido |
| `platform_app` intentando escribir | `permission denied` |
| Trigger append-only de `entitlement_changes` | `UPDATE` rechazado con `platform.entitlement_changes is append-only` |
| API contra PostgreSQL real | `/health`, `/health/live`, `/health/ready`, `/version` correctos |
| Evaluación de entitlements | Tenant A: capability permitida; tenant B: flag deshabilitado; capability desconocida denegada |
| Kill switch global | Evaluación devolvió `kill_switch_active`; luego se desactivó |
| App no mapeada | `403 tenant_app_not_mapped` |
| Request inválido | `400 invalid_capabilities` |
| Sin token | `401` |
| PostgreSQL detenido | `/health/ready` y evaluación devolvieron `503`; se recuperaron al volver la base |
| Compose con Caddy | API alcanzable a través del proxy; cabeceras de seguridad presentes y `Server` suprimido |
| DataProtection | Key ring persistido en volumen; warning de directorio efímero eliminado |
| OpenAPI | YAML parseado y validado con `openapi-spec-validator` (OpenAPI 3.1) |
| CI de GitHub Actions | Workflow ejecutado en el PR #2: build/tests, migraciones sobre PostgreSQL 18 y validación del compose en verde |
| Supabase | Sin dependencia ni configuración activa en `src/`, `deploy/`, `db/`, `tests/` ni `.github/`; sólo referencias contextuales en documentación |

La prueba de RLS se ejecutó en `tenant_entitlements`; las demás tablas tenant-scoped usan el mismo
patrón de política, pero no se probaron individualmente en F0. La prueba del trigger append-only se
hizo con `platform_migrator`; no hay todavía un rol administrativo que escriba en esa tabla.

## 3. No probado ni ejecutado

| Área | Estado |
|---|---|
| Proveedor OIDC, Authorization Code + PKCE, JWKS, refresh/revocación | **No implementado** |
| Contraseñas, MFA/TOTP, recuperación, bootstrap de usuario, `account_links` | **No implementado** |
| Login del dashboard, shell React/Vite/MUI | **No implementado** (`src/dashboard` es un placeholder documentado) |
| Gateway, caché de entitlements, middleware/enforcement en las apps | **No implementado** |
| API administrativa de planes, entitlements, flags y kill switches | **No implementado** |
| Writer de `entitlement_changes` y flujo de auditoría administrativa | **No implementado** |
| Servicio de catálogos de referencia (API, seed, curaduría) | **No implementado**; sólo DDL |
| Almacenamiento documental por app (`documents`/`document_blobs`) | **No implementado**; sólo patrón en ADR-004 |
| Migración de documentos desde Supabase Storage | **No ejecutada** |
| RLS en BP Laboral y `tenant_id` en Convenciones | **No ejecutado**; son trabajo de sus repositorios |
| Integración de Ávila, BP Laboral o Convenciones con el control plane | **No ejecutada** |
| TLS automático con un dominio real | **No probado**; el compose se probó en HTTP `:80` |
| Restauración de backup, HA, capacidad y carga | **No ejecutado** |
| Escaneo de imagen/SBOM y análisis de dependencias en CI | **No ejecutado en F0** |
| Datos reales, PII o credenciales de clientes | **No utilizados** |

## 4. Limitaciones conocidas

1. **Service token HMAC temporal.** El puente `PlatformServiceToken v1` comparte secretos con las
   apps, no tiene emisor/rotación automática ni revocación individual; un token robado es válido
   hasta su expiración (máximo 15 minutos). Debe reemplazarse por client credentials OIDC antes de
   producción. No es identidad de usuario final.
2. **Sin proveedor OIDC.** Aunque `platform.users` y `platform.memberships` existen en el DDL, no
   hay autenticación de usuarios. No se puede iniciar sesión en el shell.
3. **Enforcement incompleto.** Sólo el API de evaluación existe. Las apps y el gateway tendrán que
   integrarlo; hasta entonces un toggle no está aplicado en las aplicaciones.
4. **Sin API administrativa.** Los planes, entitlements, flags y kill switches no tienen CRUD.
   La operación de F0 se hace con datos controlados/migraciones; no hay camino de autoservicio.
5. **Auditoría de cambios sin writer.** La tabla `entitlement_changes` y su trigger están, pero
   ninguna operación la escribe todavía. Las evaluaciones no son cambios y no se auditan como
   tales.
6. **Provisioning explícito.** El plan es un techo y la concesión del tenant debe existir. Un tenant
   sin filas de `tenant_entitlements` o sin `feature_definitions` recibe denegación, aunque el plan
   esté asignado. No hay materialización automática.
7. **Capabilities y features acopladas.** En F0 cada capability necesita una definición de feature
   con el mismo key; un key no registrado se deniega. No hay un catálogo separado de features
   comerciales y operativas.
8. **RLS del control plane.** Las tablas globales no tienen RLS; son accesibles al API y el API
   filtra por el tenant del token. Las tablas tenant-scoped usan RLS con `app.tenant_id`. La
   protección frente a una consulta del API que olvide el filtro depende del GUC y de las pruebas.
9. **Roles de base.** En el compose el usuario bootstrap/migrador es superusuario; `platform_app` es
   de sólo lectura y no tiene `BYPASSRLS`. La separación de un migrador no-superusuario y un rol
   administrativo de escritura queda para operación/producto.
10. **Sin backups ni alta disponibilidad.** F0 no incluye backup automático, PITR, réplica ni
    restauración ensayada. El stage es un único nodo.
11. **DataProtection.** Las claves se persisten en un volumen, pero no se cifran con certificado
    (`No XML encryptor configured`). No hay aún cookies que las usen; el hallazgo aplica a la
    implementación de identidad.
12. **Referencia incompleta.** Los catálogos están vacíos y no hay API; no se decidió el seed ni la
    migración de datos de Convenciones/BP/Ávila.
13. **Documentos.** El patrón `bytea` de 20 MiB es una decisión de F0, no una implementación; no se
    probó concurrencia, streaming, virus scan, cifrado de campo ni retención.
14. **Sin SDK pin exacto.** `global.json` fija la familia 10.0 con `latestFeature`; el build local
    usó 10.0.116 y la imagen `sdk:10.0` resolvió 10.0.405. La diferencia de patch/feature band es
    intencional para permitir el build en ambos entornos, pero no hay una matriz de versiones
    certificada.

## 5. Riesgos residuales

| Riesgo | Impacto | Mitigación actual / siguiente |
|---|---|---|
| Robo de un secreto de service token | Acceso a evaluación de un tenant/app hasta expiración | TTL corto, secreto por app, no exponer al navegador; rotación y client credentials OIDC pendientes |
| Error de provisioning que deniega de más | Incidente de disponibilidad funcional | Mensajes/razones estables y visibilidad en Dashboard futuro; materialización asistida |
| Error de provisioning que concede de más | Riesgo comercial | El plan es techo, la concesión es explícita y la feature debe existir; revisión humana |
| Base de plataforma no disponible | Las apps no pueden evaluar (503) | Fail closed; caché de apps y kill switch operativo pendientes; HA/backups pendientes |
| GUC de tenant ausente/incorrecto | Fuga o denegación según la consulta | RLS fuerza la ausencia de filas; pruebas de acceso cruzado; revisión de cada nueva tabla |
| Secretos HMAC en `.env` | Exposición si se filtra el archivo | Ignorado por Git; permisos del host pendientes; rotación y secret manager pendientes |
| Divergencia de SDK entre local y contenedor | Build no reproducible a largo plazo | `global.json` con major/minor y band 10.0; fijar patch en un ADR de toolchain |
| Crecimiento de datos documentales en PostgreSQL | Backup/restore más lentos | Medir antes de F1; ADR para archivos grandes |
| Caddy en HTTP local | No prueba TLS | `PLATFORM_SITE_ADDRESS` admite un host real; TLS automático a validar en stage |
| Datos de referencia desactualizados | Validaciones/reportes inconsistentes | API y sincronización pendientes; no hay UI que prometa frescura |

## 6. Condiciones para avanzar a F1/producción

1. Aprobar los cuatro ADR y decidir D-01…D-09 de la auditoría.
2. Implementar OIDC propio y retirar el puente HMAC.
3. Implementar RLS en BP Laboral y resolver el modelo multi-company de Convenciones.
4. Construir la API administrativa, el writer de auditoría y el enforcement en gateway/backend.
5. Implementar catálogos, document storage por app y su migración.
6. Agregar backups, restauración ensayada, observabilidad, alertas y matriz de versiones.
7. Configurar TLS con dominio real y required status checks en el ruleset.
8. Revisar y aprobar el PR #2; **no se ha mergeado ni aprobado por el agente**.

## 7. Evidencia operativa ejecutada

- Base: `postgres:18-alpine` (PostgreSQL 18.7) con volumen en `/var/lib/postgresql`.
- Migraciones: `0001_control_plane.sql` y `0002_reference_catalogs.sql`, registro en
  `public.schema_migrations`.
- API: imagen `nexolaboral-stage-platform-api` construida desde el repo; proceso no-root; arranque
  con `ASPNETCORE_ENVIRONMENT=Staging`; conexión con `platform_app`.
- Proxy: `caddy:2.8.4-alpine`; `/health` y `/version` a través del proxy; cabeceras
  `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, HSTS; sin `Server`.
- OpenAPI: validado con `openapi-spec-validator`.
- Los contenedores de prueba son efímeros y no forman parte del entregable; el compose y los scripts
  sí.
