# NexoLaboral Platform — Contrato de integración para las apps (F0.3)

Estado: propuesto (PR #5). Este documento y el middleware de referencia son el contrato de
integración de F0.3 para que Ávila ERP, BP Laboral y Convenciones evalúen entitlements contra el
control plane. No modifica ningún repositorio de aplicación.

## Alcance

- Un único endpoint de evaluación: `POST /v1/entitlements/evaluate`.
- Autenticación: `Authorization: Bearer <service token>` (puente F0, ADR-001). El token firmado
  contiene `app` y `tid`; el cuerpo NUNCA acepta `tenant_id` ni `app`.
- Denegación por defecto: si la evaluación no puede completarse, la decisión es `denied`.
- El middleware de referencia implementa las tres reglas operativas del contrato:
  caché TTL ≤ 60 s, fail-closed y manejo de kill switch.

## Reglas operativas

| Regla | Contrato | Implementación de referencia |
|---|---|---|
| Caché | TTL máximo 60 s por (app, tenant, capability) | `cacheTtlMs` (default 30 000, máximo 60 000); app y tenant se leen del payload del token vigente |
| Fail-closed | Error de red, timeout, 5xx o respuesta malformada ⇒ `denied` con `source: "fail_closed"` | `EntitlementsClient.evaluate()` |
| Kill switch | Un kill switch activo ⇒ `denied` con `reason: "kill_switch_active"` y `source: "kill_switch"`, sin cachear el resultado positivo previo | El evaluador del API ya lo hace; el cliente no cachea si `source == "kill_switch"` **o** `reason == "kill_switch_active"` |

## Middleware de referencia (TypeScript)

Ubicación: `sdk/typescript/entitlements-client.ts`. Sin dependencias: usa `fetch` (Node 18+ y
todos los navegadores modernos). Los tests están en `sdk/typescript/entitlements-client.test.ts`.

## Cliente de referencia (.NET)

Ubicación: `sdk/dotnet/NexoLaboral.Entitlements.Client/` (proyecto `NexoLaboral.Entitlements.Client`,
net10.0, sin dependencias más allá del BCL). Equivalente al cliente TypeScript: mismas reglas de
caché, fail-closed y kill switch, con `X-Correlation-ID` por request y token Bearer resuelto en
cada llamada (soporta rotación). Tests unitarios en
`sdk/dotnet/NexoLaboral.Entitlements.Client.Tests/` (8 tests con un `DelegatingHandler` stub).

```csharp
using NexoLaboral.Entitlements.Client;

var client = new EntitlementsClient(new EntitlementsClientOptions
{
    BaseUrl = "https://platform.internal",
    ServiceToken = () => token,   // v1.* emitido para (app, tenant); rota cada 15 min
    CacheTtlSeconds = 30,          // opcional; default 30, máximo 60
});

EntitlementDecision decision = await client.EvaluateAsync("avila.sales.invoice.issue");
if (!decision.Allowed)
{
    // fail-closed: la feature no se ofrece
}
```

```ts
import { EntitlementsClient } from "../sdk/typescript/entitlements-client";

const client = new EntitlementsClient({
  baseUrl: "https://platform.internal",
  serviceToken: token, // v1.* emitido para (app, tenant); rota cada 15 min
  cacheTtlMs: 30_000,  // opcional; default 30 s, máximo 60 s
});

const decision = await client.evaluate("avila.sales.invoice.issue");
if (!decision.allowed) {
  // fail-closed: la feature no se ofrece
}
```

### Comportamiento detallado

1. **Caché**: la primera evaluación consulta el API; el resultado se cachea por `cacheTtlMs`
   (máximo 60 000 ms, se clampea). La clave incluye `app` y `tenant` extraídos del payload del
   service token vigente (sólo para particionar la caché local; la firma la valida el API) y la
   capability, de modo que dos tenants o dos apps que compartan cliente nunca comparten una
   decisión. Las siguientes evaluaciones de la misma capability para el mismo scope dentro del TTL
   no generan tráfico de red.
2. **Fail-closed**: si `fetch` lanza (red caída), responde 5xx, o el cuerpo no parsea, el cliente
   devuelve `{ allowed: false, source: "fail_closed" }` y NO cachea el error.
3. **Kill switch**: la respuesta trae `reason: "kill_switch_active"` y `source: "kill_switch"`.
   El resultado no se cachea (un kill switch puede desactivarse en cualquier momento; cachearlo
   retrasaría la propagación). Los clientes reconocen cualquiera de los dos marcadores para no
   depender de un campo ausente en una respuesta antigua.
4. **Correlación**: cada request lleva `X-Correlation-ID` generado por el cliente; la respuesta
   expone el correlation id efectivo para trazabilidad.
5. **429**: ante `429 Too Many Requests`, el cliente NO reintenta automáticamente (el API ya
   aplicó su política) y devuelve fail-closed. La app decide si reintenta más tarde.

## Contrato HTTP (resumen)

Request:

```json
POST /v1/entitlements/evaluate
Authorization: Bearer v1....
X-Correlation-ID: app-generated-id
{ "capabilities": ["avila.sales.invoice.issue"] }
```

Response 200:

```json
{
  "tenantId": "…",
  "appKey": "avila",
  "decisions": [
    {
      "capabilityKey": "avila.sales.invoice.issue",
      "allowed": true,
      "reason": "…",
      "source": "effective"
    }
  ]
}
```

Errores: 401 (token inválido/expirado), 429 (rate limit, con `Retry-After`), 5xx. Todos con
`X-Correlation-ID` y cuerpo `application/problem+json`.

## Qué NO hace este contrato

- No reemplaza la autenticación de usuarios finales (OIDC, ADR-001).
- No expone identidad de tenant desde el cliente: el tenant vive en el token firmado.
- No cachea decisiones denegadas por kill switch ni errores (fail-closed siempre re-evalúa).
- No modifica ningún repositorio de aplicación: es un paquete de referencia que las apps adoptan
  cuando integren.
