# Stage — fundación F0

`compose.stage.yml` levanta **sólo el control plane**: PostgreSQL 18, el migrador, `platform-api`
y Caddy. Las tres aplicaciones no están incorporadas todavía. No se debe añadir una tabla
compartida ni apuntar una app a esta base.

## Arranque local/stage

```bash
cp deploy/.env.example deploy/.env
# editar deploy/.env: contraseñas y secretos de servicio
docker compose -f deploy/compose.stage.yml up -d platform-postgres
docker compose -f deploy/compose.stage.yml --profile tools run --rm platform-migrator
docker compose -f deploy/compose.stage.yml up -d --build platform-api platform-edge
```

El despliegue completo del stage no se ejecutó en el PR #2; el compose fue validado con `docker
compose config`. El build de la imagen y el arranque local de PostgreSQL, migrador, API y Caddy se
ejecutaron y se reportan en `docs/F0_RISKS_AND_LIMITATIONS.md`.

## Servicios y redes

| Servicio | Publica | Redes | Notas |
|---|---|---|---|
| `platform-postgres` | No | `platform-internal` | Volumen en `/var/lib/postgresql` (PostgreSQL 18) |
| `platform-migrator` | No | `platform-internal` | Perfil `tools`; one-shot; `scripts/migrate.sh` |
| `platform-api` | No; `expose 8080` | `platform-internal`, `platform-edge` | Imagen construida desde el repo; key ring en volumen `platform-api-keys` |
| `platform-edge` | `80`/`443` | `platform-edge` | Caddy; TLS automático si `PLATFORM_SITE_ADDRESS` es un host |
| `platform-dashboard` | — | — | No existe en F0; `src/dashboard` es un placeholder documentado |

Sólo Caddy se publica. PostgreSQL no tiene puerto publicado y `platform-api` no se alcanza desde
Internet sin pasar por el borde.

## Variables

Las variables están documentadas en `.env.example`. Las importantes:

- `PLATFORM_DB_PASSWORD`: contraseña del usuario bootstrap/migrador. No se usa para la API.
- `PLATFORM_APP_PASSWORD`: contraseña de `platform_app`, el rol de sólo lectura con RLS.
- `AVILA_SERVICE_TOKEN_SECRET`, `BPLABORAL_SERVICE_TOKEN_SECRET`,
  `CONVENCIONES_SERVICE_TOKEN_SECRET`: secretos del puente HMAC de F0. Se reemplazarán por
  client credentials OIDC (ADR-001).
- `PLATFORM_SITE_ADDRESS`: `:80` para HTTP local; un host real para TLS automático de Caddy.
- `PLATFORM_COMMIT`: commit expuesto por `/version`.

Los secretos nunca se commitean. `deploy/.env` está ignorado por Git.

## Roles de base

El primer arranque de PostgreSQL ejecuta `postgres/init/01-platform-app.sh`, que crea
`platform_app` con `LOGIN` y la contraseña de `PLATFORM_APP_PASSWORD`, sin superusuario ni
`BYPASSRLS`. Las migraciones le conceden sólo `SELECT` en las tablas del control plane y de
referencia. El migrador usa el usuario bootstrap.

## Alcance y bloqueos

- No hay aplicaciones en el compose: Ávila está bloqueada por frontend/worker/Docker; BP Laboral
  necesita RLS y containerización; Convenciones necesita la decisión de tenant/Supabase de ADR-002
  y ADR-004.
- No hay worker, scheduler, Redis ni bus. Si una fase los necesita, se agregan con ADR y medición.
- No hay backup automático en F0; los respaldos y la restauración del stage quedan como tarea de
  operación.
- No se usa Supabase en ningún servicio de este compose.
