# Stage F1 — checklist de humo: Convenciones

Verificación de humo para la primera admisión (Convenciones) según
`docs/F1_STAGE_ADMISSION_CHECKLIST.md` y ADR-002 §3 (mapeo 1:1 `tenant↔company`). Los pasos que
tocan el repositorio de Convenciones se ejecutan allí; este checklist sólo verifica el lado
plataforma y la integración.

Los comandos exactos, criterios de aprobación y tiempos a medir (incluida la latencia de
activación del kill switch, acotada por el TTL de la última decisión permitida) están en
[`docs/F1_STAGE_SMOKE_RUNBOOK.md`](../../docs/F1_STAGE_SMOKE_RUNBOOK.md).

## 0. Precondiciones de plataforma

- [ ] Stage levantado: `docker compose -f deploy/compose.stage.yml up -d` con `deploy/.env`
      completado desde `env.stage-f1.example`.
- [ ] Guarda de configuración pasada: `sh deploy/stage-f1/validate-env.sh` imprime `OK`
      (rechaza placeholders `REPLACE_WITH_*` y `172.0.0.1` en `PLATFORM_KNOWN_PROXIES` antes de
      levantar el stack).
- [ ] Migraciones aplicadas (`scripts/migrate.sh` sin pendientes).
- [ ] `/health` y `/health/ready` responden 200 a través de Caddy.
- [ ] `/version` reporta el `PLATFORM_COMMIT` desplegado.
- [ ] `PLATFORM_KNOWN_PROXIES` configurado y validado (ver `FORWARDED_HEADERS.md`).

## 1. Mapeo 1:1 `tenant↔company` (ADR-002 §3)

- [ ] Tenant de plataforma creado vía `POST /v1/admin/tenants` con `Idempotency-Key` y
      `X-Correlation-ID`; estado `active`.
- [ ] Mapeo creado vía `PUT /v1/admin/tenants/{id}/apps/convenciones` con
      `externalTenantRef` = UUID de `app.company` de Convenciones (texto opaco para la
      plataforma; la plataforma no copia datos de la app).
- [ ] Unicidad verificada: intentar mapear la misma `company` a un segundo tenant falla
      (`UNIQUE (app_id, external_tenant_ref)`).
- [ ] Un tenant sin mapeo recibe `403 tenant_app_not_mapped` al evaluar.
- [ ] El mapeo aparece en `/v1/admin/changes` con el `correlation_id` del alta.

## 2. Kill switch del worker (antes de cualquier flag)

Denegación por defecto: primero el freno, después el acelerador. La capability del worker es
`convenciones.worker.process` y el handoff operativo está en
[`docs/F1_CONVENCIONES_PR_HANDOFF.md`](../../docs/F1_CONVENCIONES_PR_HANDOFF.md).

- [ ] Kill switch creado para `convenciones.worker.process` vía
      `PUT /v1/admin/kill-switches/convenciones.worker.process` con `enabled: true` y `reason`.
- [ ] Con el kill switch activo, `POST /v1/entitlements/evaluate` devuelve
      `allowed: false, source: "kill_switch"` aunque el plan y el entitlement lo permitan.
- [ ] El SDK (TypeScript o .NET) no cachea la decisión de kill switch: al desactivarlo, la
      siguiente evaluación refleja el cambio inmediatamente (TTL ≤ 60 s para el resto).
- [ ] Kill switch desactivado (`enabled: false`) tras verificar el freno, dejando la capacidad
      apagada hasta que el checklist de la app lo habilite.

## 3. Plan, entitlements y flags

- [ ] Plan creado con las capacidades del piloto en `plan_entitlements` (techo comercial).
- [ ] `tenant_entitlements` activo y vigente para cada capacidad del piloto.
- [ ] Feature flags de tenant en estado explícito (`enabled`/`disabled`); sin defaults
      implícitos.
- [ ] Evaluación end-to-end: `POST /v1/entitlements/evaluate` con el service token `v1.*` de
      `convenciones` devuelve `allowed` sólo para las capacidades concedidas.

## 4. Humo de borde y auditoría

- [ ] `PLATFORM_ADMIN_ALLOWED_IPS` verificado sin secretos: desde una IP **no** incluida en la
      allowlist, `GET /v1/admin/tenants` a través de Caddy responde `403`; desde una IP autorizada
      la request llega al API (sin operator token responde `401`, no `403`). Evidencia local:
      `sh deploy/stage-f1/verify-admin-allowlist.sh` (403 del borde y 200 del upstream de prueba).
      En stage, capturar sólo status/correlation, nunca tokens.
- [ ] `X-Forwarded-For` del cliente llega a la API (partición de rate limiting por IP real);
      un header falsificado desde Internet no cambia la partición (`FORWARDED_HEADERS.md`).
- [ ] Los cambios administrativos del alta aparecen en `/v1/admin/changes` con
      `correlation_id` propio y paginan con el cursor `(occurred_at, id)`.
- [ ] Rate limit de evaluate dispara 429 con `Retry-After` al exceder el presupuesto.
- [ ] Evidencia de cada checkbox adjuntada al PR de admisión.
