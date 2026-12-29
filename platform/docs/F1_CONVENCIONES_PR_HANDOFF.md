# F1 — Handoff/prompt para el PR de integración de Convenciones

- **Repositorio destino:** `acamposve/convencion-aspire-ai` (Convenciones). Este documento vive en
  `acamposve/nexolaboral-platform` y **no modifica** el repositorio de Convenciones.
- **Estado:** preparado en el PR #14 de la plataforma, después del cierre de la remediación F0.11
  (PR #13, merge commit `518d3f8`).
- **Rama propuesta en Convenciones:** `feat/platform-entitlements-integration`.
- **Contratos de referencia:** `docs/F1_CONVENCIONES_INTEGRATION_PLAN.md`,
  `docs/SDK_INTEGRATION_CONTRACT.md`, `docs/adr/ADR-002-tenancy-and-rls.md` §2,
  `docs/adr/ADR-003-entitlements-flags-kill-switches.md`,
  `docs/F1_STAGE_ADMISSION_CHECKLIST.md` y `deploy/stage-f1/SMOKE_CHECKLIST.md`.
- **Alcance:** integrar el SDK .NET de NexoLaboral en el worker de Convenciones, verificar el
  mapeo 1:1 `tenant ↔ company` y hacer que los kill switches de plataforma frenen el worker.
  No tocar `avila-erp`, `bp-laboral` ni el repositorio de plataforma desde el PR de Convenciones.

---

## 1. Prompt para el agente/desarrollador (copiar y pegar en Convenciones)

> Trabaja en el repositorio `convencion-aspire-ai` en una rama nueva
> `feat/platform-entitlements-integration` y abre un PR hacia `main`. El objetivo es preparar a
> Convenciones para F1 integrando el SDK .NET de NexoLaboral, sin modificar el repositorio de
> plataforma ni añadir una conexión directa a su base de datos.
>
> Lee primero, en este orden: `docs/constitution.md` de Convenciones, el contrato de plataforma
> `docs/F1_CONVENCIONES_PR_HANDOFF.md` (este documento), `docs/F1_CONVENCIONES_INTEGRATION_PLAN.md`
> y `docs/SDK_INTEGRATION_CONTRACT.md`. Aplica el principio de **denegación por defecto** y no
> aceptes identidad de tenant desde el cuerpo, query o header de una request.
>
> Implementa exactamente:
>
> 1. **SDK de NexoLaboral en el worker.** Usa el SDK .NET de referencia
>    (`sdk/dotnet/NexoLaboral.Entitlements.Client` del repo de plataforma) o una copia vendoreada
>    con procedencia explícita (repo, commit, sin cambios silenciosos). Configura `BaseUrl`,
>    `WorkerCapability` y un `serviceToken` que resuelva el token actual desde el gestor de
>    secretos en cada llamada. No hardcodees tokens ni el secreto de firma; no imprimas tokens,
>    Authorization ni secretos en logs/excepciones.
> 2. **Gate del worker.** Antes de `ProcessingQueue.ClaimAsync` evalúa la capability
>    `convenciones.worker.process`. Si `allowed` es `false` (incluido `source: "fail_closed"`,
>    401/403/429/5xx o `source: "kill_switch"`), no reclames ni ejecutes ningún run; el worker
>    debe seguir sano y reintentar en el siguiente ciclo. No metas un fallback que permita el
>    procesamiento cuando el API no responde.
> 3. **Kill switches de plataforma.** Honra los tres niveles que ya evalúa el API: global `*`, app
>    `convenciones` y capability `convenciones.worker.process`. Una decisión de kill switch no se
>    cachea (el SDK ya lo cumple); al desactivarlo, el siguiente ciclo debe reevaluar. Mantén
>    `Worker__Enabled`, `Worker__DeadlineUtc` y el rango `Worker__AllowedCompanyId` /
>    `Worker__AuthorizedCompanyId` como frenos locales; no los reemplaces por el gate remoto.
> 4. **Mapeo 1:1 `tenant ↔ company`.** El piloto es una compañía = un tenant de plataforma; el
>    `external_tenant_ref` de plataforma es el UUID de `app.company`. No añadas `tenant_id` al
>    esquema ni aceptes más de una compañía por tenant. Para F1 exige scope explícito
>    (`Worker__RequireScope=true`, `Worker__AllowedCompanyId` y `Worker__AuthorizedCompanyId`
>    iguales al UUID de la compañía piloto) y falla cerrado si un job pertenece a otra compañía.
> 5. **Token y rotación.** El token `v1.*` es emitido/entregado por la plataforma; la app no
>    implementa un emisor propio ni persiste el secreto HMAC. Resuelve el token por llamada para
>    soportar rotación y documenta el mecanismo operativo del gestor de secretos.
> 6. **Pruebas y evidencia.** Agrega tests que demuestren: (a) kill switch activo ⇒ no se reclama
>    ningún run y no hay `processing.started` nuevo; (b) API caído/5xx ⇒ fail-closed y no se
>    reclama; (c) decisión allow ⇒ el worker reclama y procesa como antes; (d) el kill switch no
>    queda cacheado y al desactivarlo el worker reanuda; (e) una compañía fuera del scope no se
>    procesa con el token del piloto; (f) no hay secretos en logs. Añade al PR la evidencia de los
>    checkboxes de §6 del plan F1 y no inventes resultados de tests no ejecutados.
>
> Fuera de alcance: cambios de esquema de Convenciones, multi-company, cambios en la plataforma,
> OIDC definitivo y cualquier edición en `avila-erp`, `bp-laboral` o `convencion-aspire-ai` desde
> este repositorio. Si falta el mapeo 1:1, el token o la capability del piloto, detente y reporta
> el bloqueo; no agregues un allow por defecto ni un fallback local.

---

## 2. Contrato exacto de la integración

### 2.1 Endpoint y headers

| Elemento | Valor |
|---|---|
| Endpoint | `POST <BaseUrl>/v1/entitlements/evaluate` |
| Autenticación | `Authorization: Bearer v1.<payload-base64url>.<firma-base64url>` |
| Contenido | `Content-Type: application/json` |
| Correlación | `X-Correlation-ID: <id generado por Convenciones>`; la respuesta lo devuelve |
| Cuerpo | `{ "capabilities": ["convenciones.worker.process"] }` |
| Identidad | `app` y `tid` salen **sólo** del token verificado; nunca del cuerpo/query/header |

El cliente de referencia .NET está en `sdk/dotnet/NexoLaboral.Entitlements.Client` (net10.0) y
los tests de contrato en `sdk/dotnet/NexoLaboral.Entitlements.Client.Tests`. La app no necesita
conocer el `tenant_id` de plataforma: el token ya lo lleva y el API resuelve el mapeo.

### 2.2 Capability del worker y kill switches

La capability única del piloto es:

```text
convenciones.worker.process
```

El API devuelve una decisión por capability. Para el worker son relevantes:

```json
{
  "capabilityKey": "convenciones.worker.process",
  "allowed": false,
  "reason": "kill_switch_active",
  "source": "kill_switch"
}
```

- `allowed: true` ⇒ el gate local puede reclamar, siempre que `Worker__Enabled=true`, el deadline
  no haya vencido y el job esté dentro del scope de compañía/configuración.
- `allowed: false` con `source: "kill_switch"` o `reason: "kill_switch_active"` ⇒ **no reclamar**;
  el SDK no cachea esta decisión, así que el siguiente ciclo reevalúa.
- `source: "fail_closed"` (red, timeout, 401/403/429, 5xx o cuerpo malformado) ⇒ **no reclamar**
  (denegación por defecto).
- Los kill switches de app (`convenciones`) y global (`*`) llegan como la misma decisión denegada;
  el worker no necesita consultar `/v1/admin/*` ni conocer los otros niveles.

### 2.3 Mapeo 1:1 `tenant ↔ company`

Regla ADR-002 §2, sin cambios de esquema en Convenciones:

- Un tenant de `platform.tenants` ↔ una `app.company` de Convenciones.
- `platform.tenant_apps.external_tenant_ref` = UUID de `app.company` (texto opaco).
- `UNIQUE (app_id, external_tenant_ref)` impide que dos tenants reclamen la misma compañía.
- Convenciones conserva `company_id` y su RLS por `company_id`; **no** se añade `tenant_id` en
  esta fase. No se simula multi-company con dos mappings.
- Un tenant sin mapeo activo devuelve `403 tenant_app_not_mapped`; el SDK lo convierte en
  `fail_closed` y el worker no debe procesar.

Para F1, el worker trabaja con el token del tenant piloto y la compañía piloto. Si el job
pertenece a otra compañía, se rechaza/omite y se registra sin PII; no se reutiliza el token del
piloto para evaluar otra compañía.

### 2.4 Configuración sugerida en Convenciones

Nombres sugeridos (ajustar a la convención de configuración existente, documentando el mapeo):

```text
Platform__Entitlements__BaseUrl=https://<platform-host>
Platform__Entitlements__WorkerCapability=convenciones.worker.process
Platform__Entitlements__ServiceToken=<resuelto del gestor de secretos, nunca commitear>
Worker__Enabled=false
Worker__RequireScope=true
Worker__AllowedCompanyId=<uuid de app.company piloto>
Worker__AuthorizedCompanyId=<mismo uuid>
```

- `Worker__Enabled` sigue siendo `false` por defecto en stage; este PR no lo activa.
- El token no se guarda en logs, respuestas, archivos versionados ni evidencia del PR.
- El `serviceToken` callback debe devolver el valor vigente en cada llamada; si el gestor de
  secretos rota el token, la siguiente evaluación usa el nuevo.

### 2.5 Secuencia recomendada en el ciclo del worker

```text
Worker__Enabled=false          -> no evaluar, no reclamar, contenedor sano
Worker__Enabled=true + sin scope válido -> fallo cerrado (no reclamar)
Worker__Enabled=true + scope de compañía válido
    -> Platform gate: evaluate("convenciones.worker.process")
        -> allowed=false / fail_closed -> no reclamar; esperar siguiente ciclo
        -> allowed=true -> ClaimAsync (con deadline y scope existentes)
```

No cambies el fencing, los leases, la recuperación, el deadline ni el rango de compañía para
"hacer pasar" el gate. El gate es una compuerta adicional; el procesamiento sólo puede ser más
restrictivo que antes.

---

## 3. Lado plataforma: precondiciones (las ejecuta el owner, no el PR de Convenciones)

Antes de aceptar el PR de Convenciones, el owner debe preparar en stage, con operator token y
`Idempotency-Key`/`X-Correlation-ID` en cada mutación:

1. Tenant de plataforma `active` y mapeo `convenciones` con `externalTenantRef` = UUID de
   `app.company`; verificar que la misma compañía no está mapeada a otro tenant.
2. Feature definition `convenciones.worker.process` para la app `convenciones`, con
   `defaultEnabled=false` inicialmente.
3. Plan del piloto con `plan_entitlements` para `convenciones.worker.process` (techo comercial).
4. `tenant_entitlements` activo y vigente para la capability.
5. `tenant_feature_flags` en estado explícito; no habilitar hasta que el worker esté listo.
6. Kill switch `convenciones.worker.process` con `enabled=true` antes de cualquier flag; al
   desactivarlo, dejar la capability en el estado acordado.
7. Service token `v1.*` para `app=convenciones` y el `tid` del tenant, entregado por el gestor de
   secretos. El secreto HMAC de la app vive en la configuración de la plataforma
   (`Platform__ServiceTokens__Secrets__convenciones`), no en Convenciones.
8. Completar `deploy/stage-f1/SMOKE_CHECKLIST.md` y la sección de Convenciones de
   `docs/F1_STAGE_ADMISSION_CHECKLIST.md`.

La plataforma no expone `/v1/admin/*` a Convenciones; esos pasos son del owner vía dashboard o
operator token. La allowlist de `/v1/admin*` (`PLATFORM_ADMIN_ALLOWED_IPS`) también es del owner
y no se comparte con la app.

---

## 4. Criterios de aceptación del PR en Convenciones

El PR no se aprueba si falta alguno de estos puntos o si la evidencia contiene tokens/secretos:

- [ ] **SDK integrado** en el worker (copia vendoreada o referencia documentada), configurado con
      `BaseUrl`, `WorkerCapability=convenciones.worker.process` y `serviceToken` por llamada.
- [ ] **Gate antes del claim**: con kill switch activo no se llama a `ClaimAsync` ni se crea un
      nuevo `processing.started`; el contenedor sigue sano.
- [ ] **Fail-closed**: API caído, timeout, 5xx, 401/403/429 o body malformado ⇒ no se reclama ni
      se procesa; no hay fallback a `Worker__Enabled` ni a una decisión local.
- [ ] **Kill switch no cacheado**: al desactivar el kill switch, el siguiente ciclo reevalúa y
      reanuda cuando el resto de las condiciones lo permiten.
- [ ] **Scope 1:1 y compañía**: `Worker__RequireScope=true`, `AllowedCompanyId` y
      `AuthorizedCompanyId` del piloto; un job de otra compañía no se procesa con el token del
      piloto; no se añadió `tenant_id` al esquema de Convenciones.
- [ ] **Frenos locales preservados**: `Worker__Enabled`, `Worker__DeadlineUtc`, leases, fencing y
      recuperación no se debilitan; el PR no activa el worker por defecto.
- [ ] **Sin secretos**: no aparecen tokens, `Authorization`, secretos HMAC ni datos de clientes en
      logs, tests, capturas o el diff.
- [ ] **Evidencia ejecutada**: tests reales de los casos (a)-(f) de §1 y evidencia de smoke de
      stage con el kill switch activo/desactivado; sin resultados inventados.
- [ ] **Mapeo verificado del lado plataforma**: `externalTenantRef` = UUID de compañía; un segundo
      tenant con la misma compañía falla por `UNIQUE (app_id, external_tenant_ref)`; un tenant sin
      mapeo devuelve `403 tenant_app_not_mapped`.

---

## 5. Fuera de alcance y bloqueos

- No se modifica `avila-erp`, `bp-laboral` ni `nexolaboral-platform` desde el PR de Convenciones.
- No se agrega `tenant_id` a Convenciones ni soporte multi-company; si aparece la necesidad, se
  requiere ADR nuevo en la plataforma y migración en Convenciones.
- No se reemplaza `Worker__Enabled` ni se relaja el scope de staging.
- No se implementa OIDC/client credentials definitivo (ADR-001): el puente `v1.*` es temporal.
- **Detente y reporta** si el tenant/mapeo 1:1 no está configurado, si el token del piloto no
  está disponible o si la capability/kill switch no fue provisionada. No inventes un allow local.
