# F1 — Plan de integración de Convenciones con la plataforma

Estado: preparación de contrato para el PR que se abrirá **en el repositorio
`convencion-aspire-ai`** (Convenciones). Este documento vive en el repo de la plataforma y **no
modifica ningún repositorio de aplicación**: define qué debe implementar Convenciones, con qué
endpoints, headers y TTL, y cómo se acepta el cambio. Aplica CONSTITUTION.md, ADR-001 (identidad y
sesiones), ADR-002 (tenancy) y ADR-003 (entitlements, flags y kill switches); no los modifica.

Handoff operativo exacto para ejecutar el PR en Convenciones:
[`docs/F1_CONVENCIONES_PR_HANDOFF.md`](F1_CONVENCIONES_PR_HANDOFF.md). Este plan es el contrato
de producto; el handoff fija la capability, el gate del worker, el scope y los criterios de
evidencia ejecutables.

## 0. Principios no negociables

1. **PostgreSQL único**: Convenciones no obtiene una base de datos propia de la plataforma ni
   accede a `nexolaboral_platform`. La única vía de acceso al control plane es el HTTPS API.
2. **Tenant resuelto por el servidor**: el token de servicio lleva `app` y `tid`; el cuerpo de
   ninguna request acepta `tenant_id` ni `app`. Convenciones nunca envía identidad de tenant.
3. **Denegación por defecto**: si la evaluación no puede completarse (red caída, timeout, 5xx,
   respuesta malformada), la decisión es `denied` (`source: "fail_closed"`). La feature no se
   ofrece.
4. **Sin tocar avila-erp ni bp-laboral**: este plan sólo compromete el repo de Convenciones y el
   lado plataforma ya desplegado.

## 1. Endpoints que consume Convenciones

| Endpoint | Método | Uso |
|---|---|---|
| `/v1/entitlements/evaluate` | POST | Único endpoint de decisión. Batch: hasta N capabilities por request |
| `/health` | GET | Health check de conectividad (opcional, para readiness de la app) |

No hay otros endpoints para apps: el alta de tenant/mapeo/plan/entitlements/flags/kill switches es
exclusiva del admin API (`/v1/admin/*`, operator token) y del dashboard, y se ejecuta del lado
plataforma según `docs/F1_STAGE_ADMISSION_CHECKLIST.md`.

## 2. Headers del request de evaluación

| Header | Obligatorio | Valor |
|---|---|---|
| `Authorization` | Sí | `Bearer v1.<payload>.<sig>` — service token de `convenciones`, firmado con el secreto compartido de la app (puente F0; objetivo OIDC según ADR-001) |
| `Content-Type` | Sí | `application/json` |
| `X-Correlation-ID` | Recomendado | ID generado por la app por request; la respuesta lo devuelve y queda en la auditoría de plataforma |

El cuerpo es `{ "capabilities": ["convenciones.<capability>"] }`. **Nunca** incluir `tenant_id` ni
`app`: el servidor los resuelve del token (denegación por defecto; un cuerpo que los traiga no
cambia la identidad).

## 3. Token de servicio: emisión, TTL y rotación

| Parámetro | Valor | Nota |
|---|---|---|
| Formato | `v1.<base64url(payload)>.<base64url(hmac)>` | HMAC-SHA256 con `CONVENCIONES_SERVICE_TOKEN_SECRET` |
| Emisión | La plataforma entrega el token a Convenciones por canal seguro (gestor de secretos) | La app no firma tokens: sólo los presenta |
| TTL máximo | 900 s (15 min) | `Platform__ServiceTokens__MaxLifetimeSeconds` en el compose |
| Clock skew tolerado | 60 s | `Platform__ServiceTokens__ClockSkewSeconds` |
| Rotación | El cliente resuelve el token en cada llamada (`serviceToken: () => token`); la plataforma publica el nuevo secreto en el gestor y la app lo recarga sin redeploy | El SDK de referencia resuelve el token por request justamente para soportar rotación |
| Alcance | Un token sirve para un (app, tenant) fijo: `tid` va dentro del token | Para otra compañía, otro token |

## 4. Reglas operativas del cliente (contrato SDK)

Convenciones integra el SDK de referencia (`sdk/typescript/entitlements-client.ts` o
`sdk/dotnet/NexoLaboral.Entitlements.Client/`) o un equivalente que respete:

| Regla | Contrato |
|---|---|
| Caché | TTL ≤ 60 s por (app, tenant, capability). Default de referencia: 30 s |
| Fail-closed | Error de red, timeout, 5xx o cuerpo malformado ⇒ `allowed: false, source: "fail_closed"`, sin cachear el error |
| Kill switch | `reason: "kill_switch_active"` y `source: "kill_switch"` ⇒ `denied`, **sin cachear** (la desactivación debe propagar en la siguiente evaluación). El SDK reconoce también `reason` si faltara `source` |
| 429 | No reintentar automáticamente; devolver fail-closed y dejar que la app decida |
| Correlación | `X-Correlation-ID` por request, expuesto en la respuesta |

## 5. Mapeo 1:1 `tenant↔company` (ADR-002 §3)

- Un tenant de plataforma = una `app.company` de Convenciones. `externalTenantRef` = UUID de la
  compañía (texto opaco; la plataforma no copia datos de la app).
- Unicidad: `UNIQUE (app_id, external_tenant_ref)` — la misma `company` no puede mapearse a dos
  tenants.
- Un tenant sin mapeo recibe `403 tenant_app_not_mapped` al evaluar.
- Multi-empresa (un tenant → varias companies) requiere un ADR nuevo; no está en alcance de F1.

## 6. Criterios de aceptación para el PR en `convencion-aspire-ai`

El PR de integración en el repo de Convenciones se acepta si y sólo si:

- [ ] **SDK integrado**: el backend de Convenciones evalúa capacidades vía
      `POST /v1/entitlements/evaluate` con el SDK de referencia o equivalente; sin conexión directa
      a la base de plataforma y sin copiar datos del control plane.
- [ ] **Fail-closed verificado**: con el API de plataforma caído, inalcanzable o respondiendo 5xx,
      la app deniega la capacidad (`source: "fail_closed"`) y no ofrece la feature. Evidencia:
      test o captura del comportamiento con el API detenido.
- [ ] **Caché TTL ≤ 60 s**: la app no evalúa más de una vez por TTL y capability; el kill switch
      no se cachea (al desactivarlo, la siguiente evaluación refleja el cambio). Evidencia: test
      unitario del cliente o log de requests.
- [ ] **Kill switch del worker**: con el kill switch de la capability
      `convenciones.worker.process` activo (o el de app `convenciones` o global `*`), el worker
      de Convenciones no reclama ni procesa aunque el plan y el entitlement lo permitan. Evidencia
      en el checklist de humo (`deploy/stage-f1/SMOKE_CHECKLIST.md` §2) y en el handoff.
- [ ] **Token y rotación**: el service token `v1.*` se carga del gestor de secretos, no del
      código; la rotación del secreto no requiere redeploy (el token se resuelve por llamada).
- [ ] **Correlación**: cada evaluación lleva `X-Correlation-ID` propio; ante un incidente, el ID
      permite encontrar la evaluación en la auditoría de plataforma.
- [ ] **Sin datos de plataforma en su esquema**: ninguna tabla de Convenciones replica
      entitlements, flags ni decisiones; la fuente de verdad es el API.
- [ ] **Mapeo 1:1 verificado**: el `externalTenantRef` configurado coincide con el UUID de
      `app.company`; un segundo tenant apuntando a la misma company falla.
- [ ] **Evaluación end-to-end en stage**: con el token de `convenciones`,
      `POST /v1/entitlements/evaluate` devuelve `allowed` sólo para las capacidades concedidas del
      piloto; una capability sin conceder devuelve `allowed: false` con su `reason`.
- [ ] **Sin regresiones**: la app funciona con la plataforma caída en modo degradado (todo
      fail-closed), y el kill switch global de la capability la apaga aunque todo lo demás esté
      bien.

## 7. Secuencia de trabajo propuesta (PR en `convencion-aspire-ai`)

1. Rama `feat/platform-entitlements-integration` en `convencion-aspire-ai`.
2. Integrar el SDK (TS o .NET) con `BaseUrl` del API de stage y `serviceToken` resuelto del
   gestor de secretos.
3. Envolver las capacidades del piloto con la decisión del API (enforcement en el backend, no
   sólo visual).
4. Pruebas: fail-closed (API caído), caché TTL, kill switch, tenant sin mapeo (403).
5. Abrir el PR con evidencia de cada criterio de aceptación de la sección 6; el checklist de humo
   de plataforma (`deploy/stage-f1/SMOKE_CHECKLIST.md`) se ejecuta en paralelo del lado plataforma.
6. La admisión formal sigue `docs/F1_STAGE_ADMISSION_CHECKLIST.md` §1 (orden: Convenciones →
   BP Laboral → Ávila ERP).

## 8. Fuera de alcance de este plan

- Cualquier cambio en `avila-erp` o `bp-laboral`.
- OIDC definitivo (ADR-001): los service tokens `v1.*` son un puente temporal de F0/F1.
- Copiar o sincronizar datos del control plane hacia Convenciones (o viceversa).
