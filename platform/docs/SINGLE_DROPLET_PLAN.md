# Plan de unificación en un solo droplet

**Fecha:** 2026-12-27  
**Estado:** propuesta arquitectónica; **no ejecutada**. No crea infraestructura ni autoriza despliegues.  
**Objetivo:** llevar las tres aplicaciones más la plataforma común a un único droplet de stage con
Docker Compose, reverse proxy, toggles desde el Dashboard y aislamiento de datos.

---

## 1. Punto de partida

| App | Despliegue actual | Base de datos | Proxy / TLS | Contenedor | Stage |
|---|---|---|---|---|---|
| **Ávila ERP** | Ninguno | PostgreSQL 18 (diseño) | No | No hay Dockerfile | No existe |
| **BP Laboral** | systemd + rsync en droplet de prueba | PostgreSQL 18 local | Proxy TLS loopback | No hay Dockerfile/compose | Droplet desechable de prueba |
| **Convenciones** | Docker Compose (API, worker, web, migrator) | Supabase PostgreSQL + Auth + Storage | Caddy + nginx | Sí | Stage HTTPS live, detrás de `main` |
| **Plataforma común** | No existe | Propuesta: PostgreSQL | Propuesta: Caddy | Propuesta | No existe |

Conclusión: no hay hoy una base de despliegue común. Convenciones es la única containerizada; BP
Laboral tiene una ruta probada pero basada en systemd; Ávila no tiene artefacto. La unificación debe
ser incremental y no puede esperar a que las tres estén "perfectas".

---

## 2. Topología objetivo

```mermaid
flowchart TB
  I[Internet] --> CADDY[Caddy · 80/443]
  CADDY --> DASH[Dashboard / Shell]
  CADDY --> AVWEB[Avila web/API]
  CADDY --> BPWEB[BP web + API]
  CADDY --> CWEB[Convenciones web]
  CADDY --> CAP[Convenciones API]
  CADDY -. no publica .-> PAPI[Platform API]

  DASH --> PAPI
  AVWEB --> PAPI
  BPWEB --> PAPI
  CAP --> PAPI

  PAPI --> PG[(PostgreSQL 18\nbase platform)]
  AVWEB --> PGA[(base avila)]
  BPWEB --> PGB[(base bplaboral)]
  CAP --> PGC[(base convenciones)]
```

Reglas de borde y red:

- Sólo **Caddy** publica `80` y `443`. PostgreSQL, APIs internas, migradores, workers y endpoints de
  operación no se publican a Internet.
- Un único proyecto Compose en el droplet; las imágenes se construyen en CI y se referencian por SHA.
- Redes Docker separadas:
  - `edge`: Caddy, Dashboard y frontends públicos.
  - `platform`: Platform API y clientes que la consumen.
  - Una red por aplicación para su web/API/worker.
  - Una red de datos por aplicación; el contenedor de PostgreSQL se conecta a todas, pero cada app
    sólo puede ver la suya y usa credenciales de su propia base.
- El Dashboard y las apps no hablan entre sí por base de datos. La única integración es por API.
- Nombres de host propuestos (sustituir `<stage-domain>` por un dominio real o un host `sslip.io`):
  - `dashboard.<stage-domain>`
  - `avila.<stage-domain>`
  - `bp.<stage-domain>`
  - `convenciones.<stage-domain>`
  - `platform.<stage-domain>` puede existir sólo para health/observabilidad interna, nunca como API
    pública de administración sin autenticación.

### 2.1 Servicios Compose propuestos

| Servicio | Imagen | Redes | Notas |
|---|---|---|---|
| `caddy` | `caddy:2.8.4-alpine` | `edge` | TLS automático, redirección HTTP→HTTPS, cabeceras |
| `dashboard` | `ghcr.io/acamposve/nexolaboral-dashboard:<sha>` | `edge`, `platform` | SPA del shell; sin acceso a bases de apps |
| `platform-api` | `ghcr.io/acamposve/nexolaboral-platform-api:<sha>` | `edge`, `platform`, `data_platform` | Control plane: tenants, planes, flags, auditoría |
| `platform-migrator` | misma imagen | `data_platform` | Perfil `tools`; one-shot |
| `avila-api` | imagen de Ávila (a crear) | `avila`, `platform`, `data_avila` | Hoy no existe Dockerfile |
| `avila-web` | imagen de Ávila (a crear) | `edge`, `avila` | Sirve la SPA; hoy no existe |
| `avila-worker` | imagen de Ávila (a crear) | `avila`, `platform`, `data_avila` | Outbox/jobs; hoy no existe |
| `bp-web` | imagen de BP Laboral (a crear) | `edge`, `bp`, `platform`, `data_bp` | API + SPA same-origin |
| `conv-web` | imagen de nginx de Convenciones | `edge`, `conv` | SPA + proxy `/api` |
| `conv-api` | imagen de Convenciones | `conv`, `platform`, `data_conv` | API |
| `conv-worker` | imagen de Convenciones | `conv`, `platform`, `data_conv` | Worker; sigue con kill switch |
| `postgres` | `postgres:18` | `data_platform`, `data_avila`, `data_bp`, `data_conv` | Una instancia, una base y un rol por app; sin puerto publicado |
| `otel-collector` | opcional | `platform` | Si se decide recolectar trazas/métricas; no es requisito de stage |

No se propone Redis, bus de mensajes ni service mesh para el primer stage. Si una app los necesita,
se agrega con ADR y medición.

### 2.2 Fragmento orientativo de Compose

No es un archivo listo para ejecutar; faltan imágenes, secretos, migradores y health checks. Sirve
para fijar la forma de la topología.

```yaml
name: nexolaboral-stage

services:
  edge:
    image: caddy:2.8.4-alpine
    ports: ["80:80", "443:443"]
    volumes:
      - ./Caddyfile:/etc/caddy/Caddyfile:ro
      - caddy_data:/data
      - caddy_config:/config
    networks: [edge]

  platform-api:
    image: ghcr.io/acamposve/nexolaboral-platform-api:${PLATFORM_TAG}
    env_file: [./secrets/platform.env]
    depends_on: [postgres]
    networks: [edge, platform, data_platform]

  dashboard:
    image: ghcr.io/acamposve/nexolaboral-dashboard:${PLATFORM_TAG}
    networks: [edge, platform]

  avila-api:
    image: ghcr.io/acamposve/avila-api:${AVILA_TAG}
    env_file: [./secrets/avila.env]
    networks: [avila, platform, data_avila]

  bp-web:
    image: ghcr.io/acamposve/bplaboral-web:${BP_TAG}
    env_file: [./secrets/bp.env]
    networks: [edge, bp, platform, data_bp]

  conv-web:
    image: ghcr.io/acamposve/convenciones-web:${CONV_TAG}
    networks: [edge, conv]

  conv-api:
    image: ghcr.io/acamposve/convenciones-api:${CONV_TAG}
    env_file: [./secrets/convenciones.env]
    networks: [conv, platform, data_conv]

  postgres:
    image: postgres:18
    env_file: [./secrets/postgres.env]
    volumes: [pgdata:/var/lib/postgresql/data]
    networks: [data_platform, data_avila, data_bp, data_conv]

volumes:
  caddy_data:
  caddy_config:
  pgdata:

networks:
  edge:
  platform:
  avila:
  bp:
  conv:
  data_platform:
  data_avila:
  data_bp:
  data_conv:
```

---

## 3. Aislamiento de datos

### 3.1 PostgreSQL

Para stage se propone **una instancia PostgreSQL, una base y un rol por aplicación**:

| Base | Dueño | Roles | Aislamiento |
|---|---|---|---|
| `nexo_platform` | Plataforma | `platform_migrator`, `platform_app`, `platform_ro` | Sólo control plane |
| `avila` | Ávila ERP | `avila_migrator`, `avila_app`, `avila_ro` | RLS forzada ya existente |
| `bplaboral` | BP Laboral | `bp_migrator`, `bp_app`, `bp_ro` | RLS a implementar; mientras, filtros EF y red separada |
| `convenciones` | Convenciones | `conv_migrator`, `conv_app`, `conv_ro` | RLS por `company_id`; adaptar identidad/claims |

Reglas:

- La aplicación nunca es dueña del esquema; el migrador corre en un contenedor one-shot.
- Los roles de aplicación no tienen `BYPASSRLS`, `CREATEDB` ni `CREATEROLE`.
- No se otorgan permisos entre bases ni se crean `dblink`/extensiones de acceso cruzado.
- Una misma instancia ahorra memoria y operación, pero comparte radio de fallo. Se acepta sólo para
  stage; producción requiere una decisión de alta disponibilidad y backups separados.
- Las pruebas de restauración se hacen por base, no sólo del clúster completo.
- Si el aislamiento del droplet se vuelve requisito de seguridad fuerte, se puede pasar a una
  instancia PostgreSQL por app; el Compose lo permite sin cambiar el contrato.

### 3.2 Archivos

- Cada app usa su propio volumen o bucket lógico; nunca un directorio raíz compartido.
- Ruta o prefijo por tenant (`tenant/<tenant_id>/...`), verificación de pertenencia y URL firmada.
- Convenciones mantiene temporalmente Supabase Storage si se decide no migrarlo; debe quedar
  documentado como excepción y fecha de revisión.
- BP Laboral mantiene el filesystem local fuera del web root; al containerizar, ese directorio pasa a
  un volumen dedicado.
- Ávila debe decidir almacenamiento (`DEC-004`) antes de implementar documentos.

### 3.3 Red y secretos

- Secretos en archivos propiedad de root con permisos restrictivos, o Docker secrets; nunca en la
  imagen ni en Git.
- Cada servicio recibe sólo las credenciales de su app y, si aplica, su token de servicio contra la
  plataforma.
- El token de servicio de una app no debe permitir administrar otras apps.
- El Dashboard no recibe credenciales de base de datos de las apps.
- Los puertos de PostgreSQL, migradores, workers y health interno no se publican.

### 3.4 Logs y observabilidad

- `correlation_id` por petición; sin PII, cuerpos sensibles ni tokens.
- Logs de acceso en el proxy; retención definida para stage.
- Health checks de Compose y endpoint `/health` de cada app.
- Métricas internas no expuestas a Internet.
- Alertas mínimas: contenedor caído, health fallando, disco, errores 5xx, cola/worker detenido.

---

## 4. Toggles desde el Dashboard

### 4.1 Fuente de verdad

El Dashboard escribe en el **Platform API**, nunca en las bases de las apps y nunca "sólo en la UI".
El Platform API valida el permiso administrativo, registra el cambio en
`platform.entitlement_changes` y devuelve el estado efectivo.

La evaluación sigue la precedencia de la constitución:

```text
kill switch global
  > ciclo de vida del tenant
  > entitlement del plan
  > feature flag por tenant/cohorte
  > override vigente
  > default deny
```

Una capacidad sólo está operativa si el tenant tiene entitlement y el flag está activo, y no hay kill
switch. Un override no puede conceder algo que el plan no incluye.

### 4.2 Enforcement en dos capas

```mermaid
sequenceDiagram
  participant U as Usuario
  participant C as Caddy
  participant G as Gateway / Dashboard
  participant A as App backend
  participant P as Platform API
  participant DB as DB de la app

  U->>C: HTTPS
  C->>G: request
  G->>P: consulta tenant/app/entitlement (cache corta)
  P-->>G: estado efectivo
  alt módulo deshabilitado
    G-->>U: 403/404 con código de entitlement
  else habilitado
    G->>A: request autenticada
    A->>P: evaluación (o caché local)
    A->>DB: consulta con tenant/RLS
    A-->>U: respuesta
  end
```

- **Gateway/borde:** puede rechazar temprano rutas de apps o módulos deshabilitados. Ayuda a la
  experiencia y reduce carga, pero no es la autoridad final.
- **Backend de la app:** middleware/filtro por petición y comprobación explícita en comandos, jobs y
  consumidores. La app debe fallar cerrada si no puede evaluar.
- **Dashboard:** muestra el estado efectivo y la fuente; si difiere de lo que el usuario cree, gana el
  servidor.
- **Jobs:** el payload incluye tenant y app; el trabajador reevalúa al iniciar. Un cambio de
  entitlement no debe quedar oculto por un job ya encolado. Para un kill switch crítico se debe
  impedir el siguiente paso o cancelar el procesamiento seguro.

### 4.3 Caché y disponibilidad

- TTL de entitlement/flag ≤ 60 s en condiciones normales.
- Los kill switches críticos tienen una ruta de invalidación inmediata; si no se puede invalidar, se
  debe poder apagar el servicio o la ruta por configuración de emergencia.
- Si la plataforma no responde:
  - las operaciones nuevas que dependen de un entitlement se deniegan;
  - una caché de lectura previamente autorizada puede usarse sólo con TTL corto y política explícita;
  - no se concede una capacidad nueva "porque no se pudo consultar".
- Un estado de error debe ser visible en el Dashboard y en las métricas, no silencioso.

### 4.4 Datos que se muestran y se auditan

- Tenant, plan, app, capability, flag, kill switch, fuente del estado (plan/override), vigencia y
  último cambio.
- Actor, fecha, motivo, antes/después y correlación de cada cambio.
- Un cambio de plan o una baja debe generar una notificación y una tarea de revisión, no sólo un
  registro.

### 4.5 Adaptación de los flags actuales

| App | Mecanismo actual | Cómo se conecta al plano común |
|---|---|---|
| Ávila ERP | `platform.feature_flags` por tenant, `TenantFeatureService` sin endpoints | Migrar la fuente de verdad a la plataforma o sincronizar; cablear middleware y comandos; mantener RLS y auditoría |
| BP Laboral | `Features:*` de entorno; el arranque desplegado rechaza flags habilitados | Retirar la restricción global; crear flags/entitlements por tenant en la plataforma y evaluar en el backend |
| Convenciones | `Worker__Enabled=false` global + cuotas/presupuestos | Mantener kill switch global de worker; modelar cuotas y presupuestos como entitlements versionados; evaluar por compañía/tenant |

No se debe implementar el toggle sólo como un `if` en la SPA ni como un valor de entorno que no
pueda cambiarse sin redespliegue.

---

## 5. Reverse proxy, TLS y sesiones

- Caddy termina TLS, redirige HTTP→HTTPS, aplica HSTS y cabeceras de seguridad.
- Cada aplicación conserva su sesión y cookie; el dominio de cookie no debe abarcar todas las apps.
- El shell usa OIDC/SSO de la plataforma; las apps reciben al usuario por redirección y mantienen su
  propia sesión local mientras no se federen.
- Los proxies internos reenvían `X-Forwarded-*` sólo desde proxies confiables; una app no confía en
  cabeceras de reenvío de un cliente cualquiera.
- Si se usa un dominio raíz común, no compartir cookies de sesión entre subdominios de aplicaciones
  con distintos niveles de confianza.
- El Dashboard no se publica como API de soporte sin autenticación y autorización.

---

## 6. Flujo de despliegue

1. CI de cada app construye y publica su imagen en GHCR, etiquetada por SHA de commit.
2. El despliegue de stage es manual (`workflow_dispatch`), con un `confirm` explícito.
3. Se actualiza una app por vez; el resto no se toca.
4. Antes de una migración destructiva o de un cambio de esquema, backup de la base afectada y
   verificación.
5. Migrador one-shot con rol de migración; nunca migraciones automáticas al arrancar la API.
6. Se levanta la nueva imagen, se espera el health check y se corre smoke sintético.
7. Rollback: volver a la etiqueta anterior de la imagen y reiniciar; las migraciones expand/contract
   deben permitir convivencia. No se hace rollback automático de datos.
8. Un merge a `main` no despliega por sí solo.
9. El teardown del droplet de prueba de BP se rige por A-008 y no se mezcla con el stage de
   plataforma sin una decisión nueva.

---

## 7. Capacidad y disponibilidad

- Stage: **8 GB RAM / 4 vCPU / 80-100 GB SSD** como punto de partida para 3 apps .NET, PostgreSQL,
  workers, platform API y proxy. Es una estimación a validar con mediciones; no es un compromiso de
  producción.
- Límites de CPU/memoria por contenedor y medición de picos en el Dashboard/OTel.
- Un solo droplet es un único punto de fallo. Se acepta para stage con datos sintéticos; producción
  requiere alta disponibilidad, backups fuera del nodo y un plan de recuperación aprobado.
- Programar respaldos de cada base y de volúmenes; rotación y prueba de restauración.
- No habilitar el worker de Convenciones ni procesamiento con datos reales sin los sign-offs
  correspondientes.

---

## 8. Ruta de migración propuesta

| Fase | Acción | Precondición | Resultado |
|---|---|---|---|
| **F0** | Crear el esqueleto de plataforma y el registro tenant/app | PR #1 aprobado | Contratos y tablas de control plane |
| **F1** | Llevar Convenciones al droplet compartido | Stage current, compose existente | App containerizada en el borde común |
| **F2** | Decidir Supabase y RLS/tenant de Convenciones | Decisión D-01/D-05 | Base e identidad con camino definido |
| **F3** | Containerizar BP Laboral | Resolver RLS/compensación y flags | BP en Compose, sin systemd |
| **F4** | Incorporar Ávila ERP | Frontend, worker, Dockerfile, flags cableados | Tercera app en el droplet |
| **F5** | Federación de identidad y toggles completos | ADR de identidad y entitlements | Dashboard con SSO y enforcement real |
| **F6** | Madurez de producción | Gates, datos reales, backups, SLO, seguridad | Aprobación explícita de producción |

Orden recomendado: **Convenciones primero** por ser la única con stage y compose; **BP después** de
RLS/containerización; **Ávila al final**, cuando deje de estar bloqueada. Ninguna de estas fases se
ejecuta en el PR #1.

### 8.1 Opciones para Supabase

| Opción | Ventaja | Coste | Recomendación |
|---|---|---|---|
| **A. Mantener Supabase externo** para Auth/DB/Storage en el primer stage | Menor riesgo y rapidez | No cumple "todo en un droplet"; dependencia externa y de red | Válida como excepción temporal, con fecha de revisión |
| **B. Migrar DB/Storage al droplet y federar Auth con la plataforma** | Acerca al objetivo de un droplet | Requiere adaptar RLS y claims, migrar datos y construir identidad | Objetivo recomendado a medio plazo |
| **C. Autohospedar todo el stack Supabase** | Mantiene APIs | Muchos contenedores, recursos y superficie de ataque | No recomendada para stage |

---

## 9. Criterios de aceptación del stage unificado

1. Un solo droplet; sólo `80`/`443` publicados; PostgreSQL y operación internos.
2. Las tres apps (o las admitidas en la fase) responden por HTTPS con health verde.
3. Cada app usa su base y su rol; no hay permisos cruzados; una prueba de acceso cruzado falla
   cerrada.
4. El Dashboard permite cambiar un entitlement/flag y la app lo hace efectivo en backend; la prueba
   negativa también pasa.
5. Los cambios de toggles quedan auditados con actor, motivo y antes/después.
6. Migraciones one-shot, backups y restauración documentados y probados.
7. Logs sin PII/secretos; alertas mínimas; rollback por etiqueta de imagen.
8. Sólo datos sintéticos; worker de Convenciones apagado salvo ventana autorizada.
9. Ningún secreto en Git, imágenes ni logs.
10. La operación se puede explicar en un runbook y no depende de memoria tribal.

---

## 10. Riesgos y decisiones

| Riesgo | Impacto | Mitigación |
|---|---|---|
| Un solo nodo | Caída total | Stage con datos sintéticos; backups; producción con HA y plan de recuperación |
| PostgreSQL compartido | Fallo o fuga entre apps | Una base/rol por app; redes segmentadas; no permisos cruzados; evaluar instancia por app |
| Ávila sin contenedor/UI/worker | No puede ingresar | Bloqueo explícito; no simular su presencia |
| BP sin RLS | Fuga entre tenants | RLS o control compensatorio aprobado antes de multi-tenant real |
| Convenciones single-tenant | Mapeo incorrecto | Decidir tenant y mapeo antes de admitir más de un cliente |
| Identidad fragmentada | SSO y soporte inconsistentes | Federación con vínculo de cuentas; no fusionar contraseñas |
| Flags sin enforcement | Capacidades vendidas sin control | Doble evaluación gateway/backend, auditoría y pruebas |
| Supabase externo | Dependencia y topología incompleta | Opción A temporal con fecha; opción B como objetivo |
| Migraciones destructivas | Pérdida de datos | Expand/contract, backup, ensayo, one-shot |
| Secretos en archivos/env | Exposición | Root-owned, permisos, rotación, sin logs; no en Git |

Decisiones pendientes: D-01 a D-09 de [AUDIT_STAGE.md](AUDIT_STAGE.md) y E-01 a E-09 de
[COMMON_EXTRACTION_MATRIX.md](COMMON_EXTRACTION_MATRIX.md).

---

## 11. No objetivos de este plan

- No aprovisiona el droplet ni cambia DNS.
- No crea las imágenes de Ávila ni de BP.
- No migra Supabase ni datos reales.
- No habilita el worker de Convenciones.
- No autoriza producción.
- No define el modelo comercial de planes ni la facturación de suscripciones.
- No promete un SLO de producción en un solo nodo.
