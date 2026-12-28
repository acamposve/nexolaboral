# Stage — fundación F0.2

`compose.stage.yml` levanta el **control plane y el dashboard**: PostgreSQL 18, migrador,
`platform-api`, `platform-dashboard` y Caddy. Las tres aplicaciones no están incorporadas todavía.
No se debe añadir una tabla compartida ni apuntar una app a esta base.

## Arranque local/stage

```bash
cp deploy/.env.example deploy/.env
# editar deploy/.env: contraseñas de roles, secretos de tokens y el resto
docker compose -f deploy/compose.stage.yml up -d platform-postgres
docker compose -f deploy/compose.stage.yml --profile tools run --rm platform-migrator
docker compose -f deploy/compose.stage.yml up -d --build platform-api platform-dashboard platform-edge
```

El dashboard queda en `http://localhost/dashboard/`. El API sigue en `http://localhost/health` y
`/v1/...`.

El despliegue completo de stage no fue un despliegue productivo; el compose fue validado con
`docker compose config`, las imágenes se construyeron y el stack se probó localmente. La evidencia
de F0.2 está en `docs/F0_2_RISKS_AND_LIMITATIONS.md`.

## Servicios y redes

| Servicio | Publica | Redes | Notas |
|---|---|---|---|
| `platform-postgres` | No | `platform-internal` | Volumen en `/var/lib/postgresql` (PostgreSQL 18); crea roles de runtime en el primer arranque |
| `platform-migrator` | No | `platform-internal` | Perfil `tools`; one-shot; `scripts/migrate.sh` |
| `platform-api` | No; `expose 8080` | `platform-internal`, `platform-edge` | Tres data sources (app/admin/audit); key ring en volumen `platform-api-keys` |
| `platform-dashboard` | No; `expose 8080` | `platform-edge` | Imagen Node build + nginx unprivileged; SPA bajo `/dashboard/`; edita mapeos, toggles y consulta auditoría |
| `platform-edge` | `80`/`443` | `platform-edge` | Caddy; TLS automático si `PLATFORM_SITE_ADDRESS` es un host; enruta `/dashboard/*` al dashboard, restringe `/v1/admin*` por `remote_ip` (`PLATFORM_ADMIN_ALLOWED_IPS`) y el resto al API |

Sólo Caddy se publica. PostgreSQL no tiene puerto publicado y el API no se alcanza desde Internet
sin pasar por el borde. El dashboard no tiene acceso a la base.

## Variables

Las variables están documentadas en `.env.example`. Las importantes:

- `PLATFORM_DB_PASSWORD`: contraseña del usuario bootstrap/migrador. No se usa para la API.
- `PLATFORM_APP_PASSWORD`: contraseña de `platform_app`, rol de sólo lectura con RLS.
- `PLATFORM_ADMIN_PASSWORD`: contraseña de `platform_admin`, rol de administración y writer de auditoría.
- `PLATFORM_AUDITOR_PASSWORD`: contraseña de `platform_auditor`, lector de auditoría.
- `PLATFORM_OPERATOR_TOKEN_SECRET`: secreto de los operator tokens `op1.*` del dashboard/admin.
- `AVILA_SERVICE_TOKEN_SECRET`, `BPLABORAL_SERVICE_TOKEN_SECRET`,
  `CONVENCIONES_SERVICE_TOKEN_SECRET`: secretos de los service tokens `v1.*` de las apps.
- `PLATFORM_SITE_ADDRESS`: `:80` para HTTP local; un host real para TLS automático de Caddy.
- `PLATFORM_ADMIN_ALLOWED_IPS`: IPs de cliente (separadas por espacio) que Caddy acepta para
  `/v1/admin*`. Default `127.0.0.1 ::1` (sólo loopback). Agregar la IP de egreso del operador para
  usar el API administrativo o el dashboard desde fuera del host. Caddy usa el IP real de la
  conexión, no `X-Forwarded-For`; una lista vacía deniega todo `/v1/admin*` (fail-closed) y una
  entrada inválida impide que Caddy cargue la configuración. La conducta se verifica sin secretos
  con `sh deploy/stage-f1/verify-admin-allowlist.sh` y se documenta en
  `deploy/stage-f1/SMOKE_CHECKLIST.md` §4.
- `PLATFORM_COMMIT`: commit expuesto por `/version`.
- `PLATFORM_KNOWN_PROXIES`: IPs (separadas por coma) de los proxies de confianza para
  `X-Forwarded-For`. En stage, la IP del contenedor `platform-caddy` en la red `platform-edge`
  (resoluble con `docker inspect`). Si queda vacío, la API no procesa `X-Forwarded-For` y las
  particiones de rate limiting por IP usan la IP del socket (el proxy), que no puede falsearse
  pero agrupa a todos los clientes detrás del proxy. Un cliente NO puede falsear su IP enviando su
  propio `X-Forwarded-For`: sólo las IPs en `KnownProxies` son aceptadas como emisores del header.

### Validación del pase de IP real (F0.5)

El pase de IP real desde el proxy está cableado así: Caddy setea `X-Forwarded-For` y
`X-Forwarded-Proto` en cada request proxied; la API procesa esos headers sólo si
`ForwardedHeaders:KnownProxies` está configurado y el socket emisor está en la lista. Para
validarlo en stage:

1. Resolvé la IP de Caddy en la red `platform-edge`:
   `docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}} {{end}}' nexolaboral-stage-platform-edge-1`
2. Poné esa IP en `PLATFORM_KNOWN_PROXIES` en `deploy/.env` y recreá `platform-api`.
3. Verificá que un request con `X-Forwarded-For` falsificado desde Internet NO cambia la
   partición: la API ignora headers de emisores que no están en `KnownProxies`.
4. `PLATFORM_TEST_MIGRATOR_CONNECTION` es una variable de tests (CI/local), nunca del compose de
   stage: el rol `platform_migrator` no debe existir como conexión de runtime en stage ni
   producción (ver `docs/DB_ROLES.md`).

Los secretos nunca se commitean. `deploy/.env` está ignorado por Git.

## Roles de base

El primer arranque de PostgreSQL ejecuta `postgres/init/01-platform-app.sh`, que crea
`platform_app`, `platform_admin` y `platform_auditor` con `LOGIN` y sus contraseñas, sin
superusuario ni `BYPASSRLS`. El migrador usa el usuario bootstrap. El detalle de privilegios está en
[`docs/DB_ROLES.md`](../docs/DB_ROLES.md).

Un volumen ya inicializado **no** vuelve a ejecutar el init script: en ese caso hay que otorgar
`LOGIN`/contraseña a los roles nuevos manualmente o recrear el stage.

## Alcance y bloqueos

- No hay aplicaciones en el compose: Ávila está bloqueada por frontend/worker/Docker; BP Laboral
  necesita RLS y containerización; Convenciones necesita la decisión de tenant/Supabase de ADR-002
  y ADR-004.
- No hay worker, scheduler, Redis ni bus. Si una fase los necesita, se agregan con ADR y medición.
- No hay backup automático, TLS real hasta configurar un host, alta disponibilidad ni restauración
  ensayada.
- El dashboard usa un operator token que se pega en pantalla y no se persiste; no hay login OIDC
  todavía. El contrato BFF/sesión está en `docs/OIDC_SESSION_CONTRACT.md`.
- Las mutaciones `/v1/admin` exigen `Idempotency-Key`; el dashboard la genera por acción. La
  tabla `platform.idempotency_keys` es operativa y sólo la usa `platform_admin`.
- No se usa Supabase en ningún servicio de este compose.
