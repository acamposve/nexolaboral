# NexoLaboral.Entitlements.Client

Cliente .NET de entitlements de la plataforma NexoLaboral (implementación de referencia, F0.4).

Contrato implementado (`docs/SDK_INTEGRATION_CONTRACT.md` en
[acamposve/nexolaboral-platform](https://github.com/acamposve/nexolaboral-platform)):

- Caché por `(app, tenant, capability)` con TTL ≤ 60 s; el scope lo da el token de servicio.
- Fail-closed: error de red, timeout, 5xx o cuerpo malformado ⇒ denegado, nunca cacheado.
- Kill switch: una decisión con `source: "kill_switch"` o `reason: "kill_switch_active"` nunca se
  cachea; se propaga inmediatamente.

## Instalación (fase intermedia del roadmap)

El paquete se publica en GitHub Packages (NuGet de `acamposve`) sólo por CI, al crear el tag
`sdk-v<semver>`. Los consumidores fijan la versión exacta (sin rangos flotantes):

```xml
<PackageReference Include="NexoLaboral.Entitlements.Client" Version="1.0.0" />
```

Configuración del feed en el consumidor (`nuget.config`):

```xml
<packageSources>
  <add key="nexolaboral" value="https://nuget.pkg.github.com/acamposve/index.json" />
</packageSources>
```

## Uso

```csharp
var client = new NexoLaboral.Entitlements.Client.EntitlementsClient(
    new EntitlementsClientOptions
    {
        BaseUrl = "https://<stage>",
        ServiceToken = () => ResolveTokenFromSecretManager(),
        CacheTtlSeconds = 30,
    });

EntitlementDecision decision = await client.EvaluateAsync(
    new[] { "convenciones.worker.process" });
```

Las capas de gate/guard de cada app (`WorkerEntitlementGate`, `PlatformEntitlementGate`, guards)
viven en el repo de cada app y **no** forman parte del paquete: son reglas de la app.

## Versionado

SemVer estricto ligado al contrato: cambios en semántica de caché, kill switch, fail-closed o
forma de `EntitlementDecision` ⇒ versión mayor. La versión mayor del SDK corresponde a la versión
de la API (`/v1`). Ver `docs/SDK_RELEASE_AND_DRIFT.md`.
