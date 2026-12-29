# Contrato de `X-Forwarded-For` / `KnownProxies` (Caddy → API)

Define quién confía en qué para el pase de IP real del cliente en stage. Aplica ADR-001 (sesión e
identidad) y el principio de denegación por defecto: lo que no está explícitamente confiado, no
se confía.

## Cadena de confianza

```
Cliente (IP real C)
   │  HTTPS
   ▼
platform-edge (Caddy)  ── setea X-Forwarded-For: C, X-Forwarded-Proto
   │                       (Caddy lo hace automáticamente en cada reverse_proxy)
   ▼
platform-api (ForwardedHeaders:KnownProxies = IP de Caddy)
```

1. **Caddy** es el único punto de entrada y setea `X-Forwarded-For` y `X-Forwarded-Proto` en cada
   request proxied. Sobrescribe lo que venga del cliente: el header que llega a la API es
   siempre el que Caddy construyó.
2. **La API** procesa esos headers sólo si el socket emisor está en
   `ForwardedHeaders:KnownProxies` (variable `PLATFORM_KNOWN_PROXIES` en `deploy/.env`, expuesta
   como `ForwardedHeaders__KnownProxies` en `deploy/compose.stage.yml`).
3. Un cliente NO puede falsear su IP enviando su propio `X-Forwarded-For`: los headers de
   emisores que no están en `KnownProxies` se ignoran y la partición usa la IP del socket.

## Reglas

- El **API administrativo** (`/v1/admin*`) tiene además un control de borde por IP en Caddy:
  `PLATFORM_ADMIN_ALLOWED_IPS` (IPs separadas por espacio; default `127.0.0.1 ::1`). Es una capa
  adicional al operator token, no un reemplazo de sus scopes; una lista vacía deniega todo admin
  y una entrada inválida impide cargar Caddy. El detalle está en `deploy/README.md`.

- `PLATFORM_KNOWN_PROXIES` contiene **sólo IPs explícitas** (una o varias separadas por coma).
  Nunca rangos públicos, nunca `0.0.0.0/0`, nunca un wildcard. En stage es la IP del contenedor
  `platform-edge` en la red `platform-edge`:
  `docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}} {{end}}' nexolaboral-stage-platform-edge-1`
- **Subredes privadas de Docker/Caddy**: las IPs de las redes internas de Docker (p. ej.
  `172.17.0.0/16` de `docker0`, `172.18.0.0/16` de un compose network, `10.x.x.x`,
  `192.168.x.x`) son valores legítimos y **no** se rechazan: la validación sólo exige que sea
  una IP explícita y bien formada, no que sea pública. El placeholder `172.0.0.1` de la plantilla
  sí se rechaza explícitamente porque no es la IP real de Caddy.
- **IPv6**: se acepta (validación estructural: grupos hex, `::` a lo sumo una vez, 8 grupos o
  menos con `::`; con `::` hacen falta 1-7 grupos explícitos). La dirección no especificada `::`,
  un `:` simple en los extremos y `:::` se rechazan: no son proxies utilizables. La forma
  IPv4-mapeada (`::ffff:1.2.3.4`) no se acepta: usar la IPv4 explícita o la forma hex completa.
- Si queda vacío, la API ignora `X-Forwarded-For` por completo: las particiones de rate limiting
  usan la IP del socket (el proxy). Es seguro pero agrupa a todos los clientes detrás del proxy
  en un solo presupuesto.
- `KnownProxies` es estático: se lee al arranque. Si la IP de Caddy cambia (recreación de la red
  compose), actualizar `deploy/.env` y recrear `platform-api`.
- `PLATFORM_TEST_MIGRATOR_CONNECTION` es una variable de tests (CI/local) y **nunca** aparece en
  el compose de stage: el rol `platform_migrator` no existe como conexión de runtime en stage ni
  producción (`docs/DB_ROLES.md`).

## Validación en stage (procedimiento)

0. Guarda previa al arranque: `sh deploy/stage-f1/validate-env.sh` debe imprimir `OK` antes de
   `docker compose up`. El script rechaza `REPLACE_WITH_*`, el placeholder `172.0.0.1`, rangos
   (`0.0.0.0/0`), wildcards e IPs malformadas en `PLATFORM_KNOWN_PROXIES`. Los validadores de IP
   tienen self-test con fixtures (IPv6 comprimida/loopback `::1` incluida, y rechazos de formato
   inválido): `sh deploy/stage-f1/validate-env.sh --self-test`.
1. Resolver la IP de Caddy en `platform-edge` (comando de arriba) y ponerla en
   `PLATFORM_KNOWN_PROXIES`; recrear `platform-api`.
2. Request legítimo a través de Caddy: la partición de rate limiting usa la IP del cliente.
3. Request directo al API con `X-Forwarded-For` falsificado (desde una IP que no está en
   `KnownProxies`): el header se ignora y la partición usa la IP del socket.
4. Sin `PLATFORM_KNOWN_PROXIES`: la partición usa la IP del proxy para todos los clientes
   (seguro, no falseable, pero grueso).
5. Allowlist de admin: `PLATFORM_ADMIN_ALLOWED_IPS` se verifica sin tokens con
   `sh deploy/stage-f1/verify-admin-allowlist.sh` (403 desde una IP no permitida; desde la IP
   autorizada la request alcanza el upstream). En stage, el equivalente es cursar
   `GET /v1/admin/tenants` desde una IP fuera y dentro de la allowlist y comparar `403` contra
   `401` (sin operator token), sin adjuntar credenciales.

## Qué NO hacer

- No agregar `0.0.0.0/0`, rangos públicos ni `AcceptAllHeaders` a `KnownProxies`.
- No confiar en `X-Forwarded-For` de clientes directos: sólo el socket proxy de confianza es
  emisor válido.
- No exponer el API fuera del borde: sólo Caddy publica puertos (80/443); el API es `expose`
  interno.
