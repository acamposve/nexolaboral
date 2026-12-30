# Integración con NexoLaboral Platform — Entitlements (F1)

Estado: **integrada y desactivada por defecto**. La integración con el plano de control de
entitlements de NexoLaboral está preparada en Ávila ERP, pero no se activa hasta que el
operador configure `Platform:Entitlements` con un token de servicio de stage. Mientras esté
desactivada, el comportamiento de Ávila es idéntico al previo a F1 y ninguna petición sale
de la aplicación.

## 1. Origen y procedencia del SDK

El cliente de entitlements se consume como el paquete oficial **`NexoLaboral.Entitlements.Client`
1.0.0** (versión exacta, sin rangos flotantes) publicado en GitHub Packages desde
`acamposve/nexolaboral-platform` (tag `sdk-v1.0.0`). Reemplaza la copia vendoreada
(`EntitlementsClient.cs` @ `c0cd888`, eliminada) mediante `PackageReference` en
[`src/Avila.Platform/Avila.Platform.csproj`](../src/Avila.Platform/Avila.Platform.csproj). El
namespace del paquete es `NexoLaboral.Entitlements.Client`; la API pública y el comportamiento
de contrato son idénticos a la copia vendoreada (que era byte a byte igual a `c0cd888`).

- Feed: `nuget.config` mapea solo `NexoLaboral.*` a
  `https://nuget.pkg.github.com/acamposve/index.json`; todo lo demás sigue resolviendo desde
  nuget.org. El archivo no contiene credenciales. CI autentica con `GITHUB_TOKEN`
  (`packages: read`) vía `setup-dotnet` `source-url`; los builds locales necesitan un token con
  `read:packages` por fuera (nuget.config de usuario) o `dotnet restore` falla con 401 contra
  `nuget.pkg.github.com`.
- Deploy/build (P7): Ávila **no tiene Docker ni workflow de deploy** — la única ruta que ejecuta
  `dotnet restore` es CI (`ci.yml`: `build-and-test` y `security`) y CodeQL (su Autobuild hace
  restore), y las tres rutas ya autentican con `GITHUB_TOKEN` (`packages: read`) vía
  `setup-dotnet` `source-url`. No hay imagen que construir ni BuildKit secret que pasar. Si en
  el futuro se agrega un `Dockerfile` o un deploy que restaure en el runner, aplicar el patrón
  ya validado: BuildKit secret (`--mount=type=secret,id=nuget_token`, `nuget.config`
  desechable borrado en el mismo `RUN`, nunca `ARG`/`COPY`) o `setup-dotnet` `source-url` +
  `NUGET_AUTH_TOKEN` (ver `convencion-aspire-ai#177` y `bp-laboral#105`).
- Drift: los cambios futuros del SDK se consumen subiendo la versión fijada en el csproj, no
  re-vendoreando; el drift queda cubierto por el job `sdk-drift` de la plataforma.

**Historial de procedencia:** la copia vendoreada original provenía de
`acamposve/nexolaboral-platform@c0cd888`
(`sdk/dotnet/NexoLaboral.Entitlements.Client/EntitlementsClient.cs`), con solo el namespace
adaptado a `Avila.Platform.Entitlements` y el cuerpo byte a byte idéntico (verificado con `diff`
contra `git show c0cd888:...`). Esa copia fue eliminada al migrar al paquete.

Contrato de referencia: `docs/SDK_INTEGRATION_CONTRACT.md` en `nexolaboral-platform`
(TTL de caché ≤ 60 s, fail-closed, kill switches nunca cacheados, `X-Correlation-ID`
propagado). Patrón validado previamente en `convencion-aspire-ai` (PR #175) y
`bp-laboral` (PR #103).

## 2. Reglas inviolables (heredadas de NexoLaboral)

- **PostgreSQL único, sin Supabase.** Ávila no añade ninguna dependencia nueva de base de
  datos; la integración es solo HTTP saliente hacia la API de la plataforma.
- **Tenant resuelto por el servidor.** El tenant viaja firmado dentro del token de servicio
  `v1.*` (`app`, `tid`); el cuerpo de la petición de evaluación nunca lleva identidad de
  tenant, y el guard rechaza cualquier decisión basada en campos del cliente.
- **Fail-closed.** Cualquier fallo local, de red, de protocolo o de configuración incompleta
  resuelve a `Allowed=false, Source="fail_closed"`. Nunca se permite un comando por error
  de la plataforma.
- **Kill switch nunca cacheado.** Una decisión con `source == "kill_switch"` o
  `reason == "kill_switch_active"` se propaga de inmediato y no se guarda en caché; el gate
  además la fuerza a denegada aunque una respuesta malformada dijera `allowed=true`.
- **Cero tablas compartidas o FKs entre apps.** La integración no crea esquemas, tablas ni
  FKs; Ávila solo consume el endpoint `POST /v1/entitlements/evaluate`.

## 3. Configuración (desactivada por defecto)

```json
{
  "Platform": {
    "Entitlements": {
      "Enabled": false,
      "BaseUrl": "https://platform.internal",
      "AppKey": "avila",
      "ServiceTokenFile": "/run/secrets/avila_service_token",
      "CacheTtlSeconds": 30,
      "TimeoutSeconds": 5,
      "CorrelationPrefix": "avila"
    }
  }
}
```

- `Enabled=false` (por defecto): el gate responde denegado sin llamar a la plataforma, el
  middleware de comandos usa el guard explícito `DisabledCommandEntitlementGuard` (permite y
  preserva el comportamiento previo) y el runner de jobs conserva su comportamiento previo.
- `Enabled=true` exige `BaseUrl` http(s), `AppKey` y una fuente de token
  (`ServiceToken` o `ServiceTokenFile`). `PlatformEntitlementsPolicy.Validate` falla el
  arranque si la configuración habilitada está incompleta.
- `ServiceTokenFile` se lee en cada evaluación, de modo que la plataforma puede rotar el
  token sin reiniciar el proceso. El token nunca se loguea.

## 4. Puntos de aplicación (command guards)

### 4.1 API — `CommandEntitlementGuardMiddleware`

Registrado en el pipeline `/api` después de `UseTenantWriteGuard` y antes de los endpoints.
Solo aplica a mutaciones (POST/PUT/PATCH/DELETE) con sesión y tenant resueltos. El mapa de
capacidades es explícito y pequeño:

| Prefijo de ruta        | Capability                 |
| ---------------------- | -------------------------- |
| `/api/v1/sales`        | `avila.sales.command`      |
| `/api/v1/purchasing`   | `avila.purchasing.command` |
| `/api/v1/inventory`    | `avila.inventory.command`  |
| `/api/v1/billing`      | `avila.billing.command`    |
| `/api/v1/accounting`   | `avila.accounting.command` |

Una ruta sin entrada en el mapa **no** se evalúa (el guard no expande su alcance
silenciosamente); esos comandos siguen bajo las reglas de autorización existentes. Denegación
→ `403` con `error=PLATFORM_ENTITLEMENT_DENIED`, capability, reason, source y correlation id.

### 4.2 Jobs / outbox — `TenantJobRunner`

El gate opcional (`ITenantJobEntitlementGate`) se evalúa **antes** de abrir la unidad de
trabajo: si la plataforma deniega, está en kill switch o la configuración está incompleta, el
job no abre conexión ni escribe. Hoy el único tipo mapeado es `OutboxDispatchJob` →
`avila.outbox.dispatch`; los tipos sin mapear no se evalúan. Nota: según ADR-009 el outbox se
consume por comandos idempotentes y no hay worker; el job marcador existe para que un futuro
worker (R2-12) tenga un punto de aplicación concreto sin cambiar el contrato de comandos.

## 5. Frontend (contrato, sin cliente aún)

Ávila no tiene SPA publicada todavía; el contrato queda fijado para el futuro cliente:

1. El frontend **nunca** decide entitlements: no interpreta roles/tenant propios ni cachea
   kill switches. Toda decisión la toma el servidor.
2. El servidor expone la denegación como `403` con cuerpo
   `{ "error": "PLATFORM_ENTITLEMENT_DENIED", "capability", "reason", "source", "correlationId" }`.
   El cliente debe tratar `source=kill_switch` o `reason=kill_switch_active` como estado
   transitorio (mostrar aviso, reintentar después), nunca como algo que convenga ocultar o
   cachear localmente.
3. El cliente propaga `X-Correlation-ID` en cada petición y lo muestra en los mensajes de
   error para trazabilidad.
4. La UI puede ocultar botones según el **resultado del servidor** (p. ej. un endpoint de
   lectura de capacidades del propio Ávila), jamás según un cálculo local.

## 6. Pruebas

- `tests/Avila.UnitTests/PlatformEntitlementGateTests.cs` (14 pruebas): propagación de
  capability/correlation/token, kill switch por `source` y por `reason` no cacheado,
  fail-closed (503) no cacheado, caché con scope (app, tenant, capability), gate desactivado
  por defecto sin llamadas HTTP, rechazo de capabilities de otra app, token ausente,
  defensa en profundidad del kill switch, token por archivo, política de configuración,
  guard desactivado y propagación de correlation id.
- `tests/Avila.ProductionTests/JobEntitlementGateTests.cs` (3 pruebas): gate desactivado
  permite (comportamiento previo), denegación del gate aborta el job antes de abrir la UoW,
  y tipos de job sin mapear no se evalúan.
- `tests/Avila.ProductionTests/CommandEntitlementGuardDiTests.cs` (3 pruebas): resolución DI
  real de `ICommandEntitlementGuard` vía `AddAvilaPlatformEntitlements` — con
  `Enabled=true` el contenedor registra y usa `PlatformCommandEntitlementGuard` (fail-closed
  ante plataforma inaccesible, nunca el guard permisivo); con `Enabled=false` y sin
  configuración se resuelve `DisabledCommandEntitlementGuard` (único caso con comportamiento
  previo a F1). Cubre el pendiente de DI registrado en
  `nexolaboral-platform/docs/F0_13_RISKS_AND_LIMITATIONS.md` (riesgo 3) y respaldado por el
  paso 6.3 del runbook de smoke de stage.

## 7. Riesgos y pendientes

- **Sin token en stage, el gate está desactivado**: los comandos no se evalúan contra la
  plataforma. Activarlo requiere token `v1.*` firmado para `("avila", tenant)` y `BaseUrl`
  alcanzable; mientras falte, la protección de entitlements no está en vigor (fail-open
  operativo, no de seguridad: las reglas de autorización internas siguen aplicando).
- **Mapa de capacidades parcial**: solo los módulos sales/purchasing/inventory/billing/
  accounting están mapeados; administration, identity y audit no lo están a propósito hasta
  definir sus capabilities.
- **Caché por proceso**: la caché del SDK vive en memoria por instancia; en un despliegue con
  varias instancias, un kill switch puede tardar hasta el TTL (≤ 60 s) en ser visible en las
  instancias que ya tenían una decisión cacheada. Las decisiones de kill switch nunca se
  cachean, así que el peor caso es el TTL de una decisión previa permitida.
- **Worker de outbox pendiente**: no hay worker en el repositorio (ADR-009); el gate de jobs
  está cableado en `TenantJobRunner` y probado, pero su activación real depende de R2-12.
- **Rotación de token**: con `ServiceToken` estático, la caché del SDK queda con scope del
  token anterior hasta expirar (≤ 60 s); con `ServiceTokenFile` la rotación es inmediata.
- **CI**: el PR debe mantener build + tests + security scans en verde (ver estado en el PR).
