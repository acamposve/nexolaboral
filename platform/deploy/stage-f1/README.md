# Stage F1 — paquete de arranque

Plantillas y checklists para incorporar la primera aplicación (Convenciones) al stage de la
plataforma. Todo lo que hay aquí son plantillas de ejemplo **sin valores reales**: los secretos
reales viven en el gestor de secretos y en `deploy/.env` (ignorado por Git). No modifica
CONSTITUTION.md ni los ADR-001..ADR-004; los aplica.

Contenido:

| Archivo | Propósito |
|---|---|
| [`env.stage-f1.example`](./env.stage-f1.example) | Plantilla de variables/secretos de ejemplo para stage F1 (sin valores reales) |
| [`validate-env.sh`](validate-env.sh) | Guarda fail-closed: valida `deploy/.env` y rechaza placeholders (`REPLACE_WITH_*`) y `172.0.0.1` en `PLATFORM_KNOWN_PROXIES` antes de levantar el stack |
| [`SMOKE_CHECKLIST.md`](SMOKE_CHECKLIST.md) | Checklist de humo para Convenciones: mapeo 1:1 `tenant↔company` y kill switch del worker |
| [`FORWARDED_HEADERS.md`](FORWARDED_HEADERS.md) | Contrato de `X-Forwarded-For` / `KnownProxies` entre Caddy y la API |
| [`verify-admin-allowlist.sh`](verify-admin-allowlist.sh) | Verificación viva de `PLATFORM_ADMIN_ALLOWED_IPS`: 403 desde IP no permitida y acceso desde IP autorizada, sin tokens ni secretos |

Uso:

```bash
cp deploy/stage-f1/env.stage-f1.example deploy/.env   # reemplazar cada placeholder
sh deploy/stage-f1/validate-env.sh                    # guarda: falla si queda algún placeholder
docker compose -f deploy/compose.stage.yml up -d      # sólo después de un OK de validación
# completar el checklist de humo de Convenciones antes de emitir el primer service token
```

La validación es **obligatoria**: si `validate-env.sh` no imprime `OK`, el stack no se levanta.
El script rechaza (entre otros) exactamente los dos errores que la plantilla deja a propósito:
cualquier valor `REPLACE_WITH_*` sin reemplazar y el placeholder inválido `172.0.0.1` en
`PLATFORM_KNOWN_PROXIES` (además de rangos como `0.0.0.0/0`, wildcards e IPs malformadas).

El orden de admisión completo y las precondiciones por app están en
[`docs/F1_STAGE_ADMISSION_CHECKLIST.md`](../docs/F1_STAGE_ADMISSION_CHECKLIST.md).
