# F1 — Checklist de admisión de aplicaciones a stage

Estado: borrador operativo para F1. Define el orden de admisión y las precondiciones de
toggles/RLS para incorporar aplicaciones al stage de la plataforma. No modifica CONSTITUTION.md ni
los ADR-001..ADR-004; los aplica. Sin tocar los repos de las apps desde aquí: cada checklist de
app se ejecuta en su propio repositorio.

## Orden de admisión

**Convenciones → BP Laboral → Ávila ERP.**

La razón del orden es el costo de precondiciones, no la importancia comercial:

1. **Convenciones** primero: su aislamiento ya es RLS por `company_id` (ADR-002 §3) y el mapeo es
   1:1 (`external_tenant_ref` = UUID de `company`). No requiere cambios de esquema en la app para
   el piloto.
2. **BP Laboral** segundo: condicionada a RLS obligatoria (ADR-002 §3.3). No se admiten tenants de
   clientes ni tokens multi-tenant hasta que RLS esté implementada y probada en su repositorio.
3. **Ávila ERP** al final: es el sistema de registro comercial; su admisión implica el mayor
   volumen de capacidades y el mayor riesgo de regresión, y se hace con la plataforma ya probada
   con dos apps.

## Precondiciones globales (antes de la primera app)

- [ ] Stage desplegado y estable: `docker compose -f deploy/compose.stage.yml up -d` con
      `PLATFORM_SITE_ADDRESS` de host real (TLS de Caddy activo).
- [ ] `PLATFORM_KNOWN_PROXIES` configurado con la IP de `platform-edge` (pase de IP real
      verificado según `deploy/README.md` §"Validación del pase de IP real (F0.5)").
- [ ] Migraciones al día en stage (`scripts/migrate.sh` sin pendientes; incluye
      `0006_audit_cursor_index`).
- [ ] Backups: dump diario de `nexolaboral_platform` y restauración ensayada una vez.
- [ ] `PLATFORM_COMMIT` inyectado en el compose y `/version` reportando el commit desplegado.
- [ ] Operator token rotado y guardado en el gestor de secretos; sin secretos en `deploy/.env`
      compartido.
- [ ] CI en verde en `main` (matriz completa: build, unit, integration PG18, SDK .NET, SDK TS,
      Redocly, compose config, dashboard).

## 1. Convenciones (`convenciones`)

Precondiciones en el repositorio de Convenciones (no en este repo):

- [ ] Cliente del SDK (TypeScript o .NET) integrado en su backend, con `BaseUrl` del API de
      plataforma y service token `v1.*` de `convenciones`.
- [ ] Fail-closed verificado: sin respuesta del API, la app deniega (contrato
      `docs/SDK_INTEGRATION_CONTRACT.md`).
- [ ] Sin conexión a la base de plataforma y sin copia de datos del control plane.

Precondiciones en la plataforma (este repo, vía dashboard/admin API):

- [ ] App registrada: `platform.apps` con clave `convenciones` (ya existe en la migración 0001).
- [ ] Tenant de plataforma creado y mapeado 1:1: `tenant_apps.external_tenant_ref` = UUID de
      `app.company`. Un tenant = una compañía (ADR-002 §3); multi-empresa requiere ADR nuevo.
- [ ] Plan con las capacidades de Convenciones en `plan_entitlements` (techo comercial).
- [ ] `tenant_entitlements` activos y vigentes para las capacidades del piloto.
- [ ] Feature flags de tenant en estado conocido (`enabled`/`disabled` explícito; sin defaults
      implícitos).
- [ ] Kill switches definidos para las capacidades de IA antes de habilitar cualquier flag
      (denegación por defecto: si no hay decisión, no hay capacidad).
- [ ] Verificación end-to-end: `POST /v1/entitlements/evaluate` con el service token devuelve
      `allowed` sólo para las capacidades concedidas; un tenant sin mapeo recibe 403
      `tenant_app_not_mapped`.

## 2. BP Laboral (`bplaboral`)

**Puerta de entrada: RLS implementada y probada en su repositorio (ADR-002 §3).** Sin RLS no hay
admisión, aunque exista la excepción temporal del droplet de prueba.

- [ ] RLS `ENABLE` + `FORCE` sobre todas las tablas tenant-scoped, política `tenant_isolation`
      con `app.tenant_id` bigint fijado por la sesión de la app.
- [ ] Rol de aplicación sin `BYPASSRLS` y sin ser dueño de las tablas.
- [ ] Pruebas de acceso cruzado en su repo: lectura, escritura, exportación, adjuntos y jobs
      entre dos tenants distintos deben fallar cerrados.
- [ ] Tenants de referencia 83/0/1 mapeados explícitamente como datos de referencia, sin mezclar
      con tenants de clientes.
- [ ] Migraciones por expansión con backfill por tenant y backup previo (en su repo).
- [ ] Sólo después de RLS: registro de app, tenant de plataforma, mapeo con `external_tenant_ref`
      = ID legacy (bigint como texto), plan, entitlements, flags y kill switches (mismo checklist
      de plataforma que Convenciones).
- [ ] La excepción de stage del droplet de prueba expira antes de la admisión; requiere
      aprobación explícita del propietario (ADR-002 §3).

## 3. Ávila ERP (`avila`)

- [ ] Reemplazo de `platform.feature_flags` local por evaluación contra el API (el SDK .NET es la
      referencia; la tabla local puede coexistir como caché de sólo lectura durante la
      transición, nunca como fuente de verdad).
- [ ] Enforcement en comandos (no sólo visual): cada comando que consume una capacidad verifica
      la decisión del API en su backend.
- [ ] Mapeo `tenant_apps` por cada empresa/sucursal expuesta: `external_tenant_ref` = tenant UUID
      de Ávila; la frontera tenant→empresa→sucursal queda dentro de Ávila.
- [ ] Plan y capacidades iniciales definidos y cargados vía admin API con `Idempotency-Key`.
- [ ] Kill switches por capability cargados antes de habilitar flags de tenant.
- [ ] Carga de `X-Correlation-ID` en cada evaluación para trazabilidad con la auditoría.
- [ ] Verificación de aislamiento: un tenant de Ávila sin mapeo no puede evaluar capacidades
      (403), y un token de otra app no puede evaluar capacidades de Ávila.

## Cierre de cada admisión

- [ ] Auditoría: los cambios administrativos del alta (tenant, mapeo, entitlements, flags)
      aparecen en `/v1/admin/changes` con `correlation_id` propio.
- [ ] Rate limiting verificado con la IP real del cliente (no la del proxy) en las particiones.
- [ ] Documentar en el PR de admisión la evidencia de cada checkbox marcado.
- [ ] Riesgos residuales registrados en el doc de riesgos de la fase correspondiente.
