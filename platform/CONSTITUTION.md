# Constitución de NexoLaboral Platform

**Versión:** 0.1.1
**Fecha:** 2026-12-27  
**Propietario:** Alex Campos Velazquez (`@acamposve`)  
**Estado:** vigente tras el merge del PR #1. Las decisiones de implementación F0 se registran en [docs/adr/](docs/adr/README.md) y se proponen en el PR #2.

---

## 0. Precedencia y alcance de este documento

NexoLaboral Platform es la **base común y orquestador** de tres aplicaciones que ya existen como
productos independientes: **Ávila ERP**, **BP Laboral** y **Convenciones**. No es un cuarto dominio de
negocio ni un ERP unificado; es el plano de control, el shell/dashboard y el contrato de integración
que permite operarlos como una plataforma.

Reglas de precedencia:

1. Esta constitución gobierna lo **transversal**: tenancy de plataforma, identidad federada,
   entitlements/flags, catálogos de referencia, auditoría, despliegue unificado, seguridad de la
   plataforma y política de cambios.
2. Cada aplicación conserva su constitución, ADR y reglas de dominio mientras no se integren
   explícitamente a un servicio común. En conflicto sobre un asunto transversal, prevalece esta
   constitución; la decisión se registra como ADR y necesita aprobación del propietario.
3. Ningún documento de este repositorio autoriza por sí mismo un merge, un despliegue a producción,
   una migración de datos reales ni el procesamiento de información de clientes.
4. Una afirmación técnica sólo se considera evidencia si se ejecutó o se inspeccionó en el estado
   de árbol indicado. "Debería funcionar" no es evidencia.

---

## 1. Propósito y resultados esperados

La plataforma debe permitir que una misma organización cliente:

- tenga una identidad y un contrato de tenancy únicos;
- acceda a los tres productos desde un shell común;
- reciba, por plan y por contrato, sólo las capacidades habilitadas;
- opere con aislamiento de datos verificable entre clientes;
- tenga auditoría y trazabilidad de accesos, cambios administrativos y acciones sensibles;
- pueda crecer a un solo droplet de stage sin reescribir los dominios.

No es objetivo de esta fundación fusionar esquemas de negocio, compartir tablas entre aplicaciones,
convertir cada módulo en microservicio ni reescribir los productos. La extracción se hace por
contratos y límites explícitos, no por copia de tablas.

---

## 2. Principios irrenunciables

1. **El tenant es la frontera de aislamiento.** Todo dato de negocio pertenece a un tenant y toda
   consulta se resuelve con el tenant del llamador autenticado.
2. **El servidor es la autoridad.** La UI oculta; el backend decide. Un control de UI nunca sustituye
   una comprobación de autorización o de entitlement.
3. **Cada aplicación es dueña de su dominio y de su base.** No hay consultas cruzadas directas ni
   claves foráneas entre bases de aplicaciones.
4. **Denegación por defecto.** Si no existe permiso, entitlement o flag explícito, la operación se
   rechaza.
5. **Monolito modular por aplicación.** La plataforma no impone microservicios. Los límites de módulo
   se verifican con pruebas de arquitectura y con contratos versionados.
6. **Configuración versionada y auditable.** Flags, entitlements, planes, catálogos y reglas de
   plataforma tienen vigencia, origen, actor y historial.
7. **Datos sintéticos en stage.** Stage nunca recibe datos reales de clientes sin autorización
   expresa del propietario y sin un plan de privacidad aprobado.
8. **Un cambio, una rama, un PR.** `main` está protegida y no se actualiza por push directo.
9. **Evidencia antes que afirmación.** Pruebas ejecutadas, CI verde y hallazgos con archivo/commit.
10. **El propietario decide.** Ningún agente de IA aprueba ADR, hace merge, despliega, rota
    credenciales ni accede a datos reales sin instrucción explícita.

---

## 3. Arquitectura de referencia

```mermaid
flowchart TB
  U[Usuario] --> EDGE[Reverse proxy / TLS]
  EDGE --> SHELL[Shell + Dashboard]
  EDGE --> AVILA[Ávila ERP]
  EDGE --> BP[BP Laboral]
  EDGE --> CONV[Convenciones]

  SHELL --> PLATFORM[Plataforma común]
  AVILA --> PLATFORM
  BP --> PLATFORM
  CONV --> PLATFORM

  PLATFORM --> DB_P[(DB plataforma)]
  AVILA --> DB_A[(DB Ávila)]
  BP --> DB_B[(DB BP)]
  CONV --> DB_C[(DB Convenciones)]
```

### 3.1 Componentes

| Componente | Responsabilidad | No es responsable de |
|---|---|---|
| **Plataforma común** | Registro de tenants y aplicaciones, mapeo tenant↔app, identidad federada/SSO, planes, entitlements, feature flags, catálogos de referencia, sumidero de auditoría, gateway de integración | Datos de ventas, nómina, convenciones o cualquier dato de dominio |
| **Shell / Dashboard** | Navegación, onboarding de tenants, asignación de planes, toggles, consulta de auditoría, salud de aplicaciones y acceso a soporte | Reglas de negocio, cálculo de dominio, autorización final |
| **Ávila ERP** | ERP multiempresa y multi-tenant: ventas, compras, inventario, facturación, contabilidad | Identidad global, plan comercial de la plataforma |
| **BP Laboral** | Personas, cargos, compensación, beneficios, desempeño y nómina | Tenancy de plataforma, facturación de suscripción |
| **Convenciones** | Convenciones colectivas, negociación, comparación, biblioteca legal y publicación | Tenancy de plataforma, identidad federada |

### 3.2 Reglas de dependencia

- El shell llama únicamente a APIs de plataforma y a APIs de aplicación publicadas. No lee bases de
  datos de aplicaciones.
- Una aplicación puede llamar a la plataforma para resolver tenant, flags, catálogos y auditoría.
- La plataforma no consulta tablas de negocio de una aplicación. Puede llamar a endpoints de salud o
  de consumo explícitamente contratados.
- Las integraciones entre aplicaciones se hacen por API versionada o evento de integración con
  idempotencia; nunca por join entre bases ni por acceso a tablas ajenas.
- El shell no contiene reglas de dominio ni decisiones de autorización. La UI sólo refleja el estado
  efectivo que devuelve el servidor.

### 3.3 Estilo de integración

Cada aplicación sigue siendo un monolito modular. La plataforma no exige un bus de eventos para
stage. Los efectos externos se publican mediante outbox cuando la aplicación ya lo soporta o mediante
un adaptador idempotente; el primer contrato de integración será HTTP con versionado, no una base de
datos compartida.

---

## 4. Modelo de tenancy y aislamiento

### 4.1 Definiciones

- **Tenant:** organización cliente con contrato y frontera de aislamiento. Su identificador canónico
  es un UUID de la plataforma.
- **Aplicación:** producto que se opera (Ávila ERP, BP Laboral, Convenciones).
- **Empresa (`company`):** entidad jurídica dentro de un tenant. No reemplaza al tenant.
- **Membresía:** relación usuario↔tenant con rol y alcance. Un usuario puede pertenecer a más de un
  tenant si el producto lo requiere.

### 4.2 Registro y mapeo

La plataforma mantiene como mínimo:

```text
platform.tenants              (id uuid, nombre, estado, plan)
platform.apps                 (id, clave, nombre, estado)
platform.tenant_apps          (tenant_id, app_id, external_tenant_ref, estado)
platform.memberships          (tenant_id, user_id, estado, alcance)
```

`external_tenant_ref` es una referencia opaca que preserva el identificador local de la aplicación.
Puede ser un UUID (Ávila), un entero histórico (BP Laboral, incluidos los tenants de referencia 83,
0 y 1) o el identificador de compañía que se decida para Convenciones. No se fuerza un tipo numérico
ni se reescriben los identificadores de negocio existentes.

### 4.3 Controles obligatorios

Toda tabla de negocio de una aplicación debe:

1. tener `tenant_id` explícito y no nulo;
2. estar protegida por RLS habilitada y forzada, o por un control compensatorio aprobado por ADR;
3. usar el rol de aplicación sin `BYPASSRLS` ni privilegios de dueño;
4. filtrar por tenant en la capa de aplicación como segunda barrera, nunca como única barrera;
5. usar claves foráneas compuestas con `tenant_id` cuando la tabla referenciada es tenant-scoped;
6. que sus índices de consulta empiecen por `tenant_id`;
7. que las restricciones de unicidad incluyan el tenant;
8. que cualquier trabajo asíncrono reciba el tenant de forma explícita y abra su propio contexto.

Controles adicionales:

| Superficie | Control |
|---|---|
| Resolución del tenant | Sólo desde token/sesión autenticada y mapeo de plataforma. Nunca `X-Tenant-Id` como fuente de verdad |
| Archivos | Prefijo o bucket por tenant; URL firmada; verificación de pertenencia antes de firmar |
| Caché | Clave con `tenant_id` y versión; prohibido cachear agregados entre tenants |
| Búsqueda y reportes | Filtro obligatorio por tenant; exportaciones auditadas |
| Jobs y outbox | Tenant en el payload; contexto explícito por job; prohibido estado global |
| Soporte de plataforma | Acceso temporal, con ticket, justificación, mínimo privilegio y auditoría; escritura entre tenants sólo como excepción aprobada |
| Pruebas | Acceso cruzado denegado en lectura, escritura, exportación, adjuntos y jobs |

### 4.4 Deuda actual que esta constitución no oculta

La auditoría documenta tres modelos incompatibles: Ávila usa `tenant_id` UUID con RLS forzada; BP
Laboral usa `tenant_id` numérico con filtros EF y sin RLS implementada; Convenciones es single-tenant
por decisión y aísla por `company_id` con RLS. La base común debe adoptar una decisión explícita y
registrarla como ADR antes de afirmar que un tenant de plataforma equivale a una compañía local.

### 4.5 Ciclo de vida

Un tenant puede estar `pending`, `active`, `suspended` o `closing`. La suspensión bloquea escrituras
y conserva lectura/exportación según la política de la aplicación; no borra datos. El cierre exige
exportación, verificación de obligaciones legales, retención y auditoría. La eliminación es
irreversible y requiere aprobación expresa.

---

## 5. Seguridad

### 5.1 Identidad y sesión

- La plataforma debe ofrecer un punto único de identidad para el shell (OIDC/SSO) y permitir que cada
  aplicación conserve su autoridad de autenticación mientras migra. No se comparten contraseñas ni
  sesiones entre aplicaciones.
- Un usuario de plataforma se vincula a cuentas locales mediante un identificador estable. La
  identidad no se duplica en tablas de dominio.
- MFA es obligatorio para roles privilegiados, acceso a soporte y acceso a producción. Las sesiones
  privilegiadas son cortas, revocables y auditadas.
- La federación debe preservar el `sub` estable, el `tenant_id` autorizado y los roles/capacidades.
  Un token de una aplicación no habilita otra sin una membresía válida en la plataforma.

### 5.2 Autorización

- La autorización de negocio sigue siendo de la aplicación: RBAC/capabilities, alcance por empresa,
  sucursal o departamento según el dominio.
- La plataforma autoriza acceso al shell, administración de tenants, planes, entitlements, flags y
  soporte. No autoriza operaciones de dominio.
- Un entitlement habilita una capacidad comercial; no reemplaza un permiso de negocio. Ambas
  comprobaciones deben pasar.
- Denegación por defecto. Los roles son plantillas o catálogos explícitos; no existe "superusuario
  implícito" que omita RLS o auditoría.

### 5.3 Secretos y superficie de ataque

- Secretos sólo en almacenamiento aprobado del entorno; nunca en Git, imágenes, logs, fixtures o
  prompts.
- Roles de base separados: migrador, aplicación y lectura de soporte. La aplicación nunca es dueña
  del esquema ni tiene `BYPASSRLS`.
- TLS en el borde; base de datos, métricas internas y endpoints de operación no publicados a Internet.
- Cabeceras de seguridad, límites de tasa y validación de entrada en todos los servicios expuestos.
- Logs sin PII, tokens, cuerpos sensibles ni secretos; correlación por `correlation_id`.

### 5.4 Auditoría

- Las acciones administrativas de la plataforma (alta de tenant, plan, entitlement, flag, soporte,
  acceso) y las operaciones sensibles de cada aplicación deben dejar evidencia append-only con actor,
  tenant, aplicación, recurso, acción, resultado, origen y correlación.
- La auditoría no reemplaza RLS ni la autorización. Un acceso directo a la base no puede quedar
  silenciado.
- Retención mínima definida por el propietario y por las obligaciones legales de cada producto. La
  exportación y el borrado se auditan.

### 5.5 Cadena de suministro

Dependencias fijadas, lockfiles, análisis de vulnerabilidades, escaneo de secretos y SBOM en CI.
Las imágenes se versionan por SHA de commit. La publicación de una imagen no autoriza su despliegue.
Ningún agente de IA recibe credenciales de producción.

---

## 6. Feature flags, entitlements y kill switches

### 6.1 Tres conceptos distintos

| Concepto | Pregunta que responde | Duración | Dueño |
|---|---|---|---|
| **Entitlement** | ¿El contrato/plan del tenant incluye esta capacidad? | Contrato/plan | Plataforma |
| **Feature flag** | ¿Esta capacidad está activa para este tenant, cohorte o app? | Operativa, temporal | Plataforma |
| **Kill switch** | ¿Debemos apagar globalmente una capacidad o servicio ahora? | Emergencia | Plataforma / operaciones |

Una capacidad sólo está operativa si el entitlement existe **y** el flag está activo **y** no hay un
kill switch que la apague. El entitlement no es un permiso de usuario.

### 6.2 Evaluación

Orden de evaluación propuesto:

1. **Kill switch global** de app o capacidad: si está activo, denegar.
2. **Ciclo de vida del tenant**: si está suspendido/cerrando, denegar escrituras según política.
3. **Entitlement**: si no existe entitlement activo para `tenant_id + app_id + capability`, denegar.
4. **Flag**: si la capacidad está deshabilitada para el tenant/cohorte, denegar.
5. **Override explícito**: un override vigente puede habilitar o deshabilitar una capacidad ya
   entitlementada. Un override nunca puede conceder algo que el plan no incluye ni vencer un kill
   switch.
6. Si no hay información, **denegar** y registrar el motivo.

Los estados y overrides tienen vigencia (`effective_from`, `expires_at`), motivo y actor. Los
cambios se auditan y se pueden revertir.

### 6.3 Puntos de enforcement

- **Gateway/borde:** puede rechazar temprano rutas de apps o módulos deshabilitados para el tenant.
  Es una optimización y una defensa adicional, no el único control.
- **Backend de cada aplicación:** middleware/filtro por petición y comprobación explícita en
  comandos, jobs y consumidores de eventos. Si el entitlement no se puede resolver, la operación
  falla cerrada.
- **Dashboard:** escribe la intención del propietario. No decide el resultado efectivo. Debe mostrar
  la fuente del estado (plan, override, flag, kill switch).
- **Caché:** TTL corto y acotado (objetivo ≤ 60 s). Los kill switches críticos deben invalidar o
  saltar la caché de forma inmediata.
- **Trabajo asíncrono:** el payload incluye tenant y app; el trabajador vuelve a evaluar el
  entitlement al iniciar. Un cambio de plan o un kill switch no debe quedar bloqueado por un job ya
  encolado.

### 6.4 Modelo de datos propuesto

```text
platform.feature_definitions      (key, app_id, descripcion, default_enabled, tipo)
platform.plans                    (code, nombre, estado)
platform.plan_entitlements        (plan_code, capability_key)
platform.tenant_entitlements      (tenant_id, capability_key, estado, vigencia, origen)
platform.tenant_feature_flags     (tenant_id, feature_key, enabled, vigencia)
platform.global_kill_switches     (key, enabled, motivo, actor, actualizado_en)
platform.entitlement_changes      (append-only: actor, tenant, cambio, antes, despues, motivo)
```

Los nombres exactos pueden cambiar por ADR; lo que no puede cambiar sin ADR es que la fuente de
verdad sea la plataforma, que la evaluación sea del lado servidor y que exista historial auditable.

### 6.5 Adaptación de los mecanismos existentes

| Aplicación | Estado actual | Adaptación requerida |
|---|---|---|
| Ávila ERP | `platform.feature_flags` por tenant y `TenantFeatureService`; el servicio no está cableado a endpoints/commands | Exponer contrato de plataforma, aplicar en middleware y comandos, conservar RLS y auditoría |
| BP Laboral | Flags de entorno `Features:*`; el arranque desplegado rechaza cualquier flag habilitado | Crear flags/entitlements por tenant en la plataforma; resolver el conflicto con la validación de arranque |
| Convenciones | `Worker__Enabled` global, cuotas por empresa y presupuestos de IA | Modelar cuotas y presupuestos como entitlements versionados; mantener el kill switch global como capa separada |

### 6.6 Reglas de cambio

- Sólo roles autorizados de plataforma cambian entitlements, flags o kill switches.
- Toda modificación exige motivo y queda auditada; las bajas y los cambios de plan requieren
  aprobación del propietario.
- Un cambio de plan no borra datos ni revoca inmediatamente sesiones; el efecto se aplica en la
  siguiente evaluación y se comunica al tenant.
- No se usan flags para ocultar defectos de autorización ni como mecanismo de migración de datos sin
  un ADR.

---

## 7. Datos, esquemas y catálogos de referencia

- **Una base por aplicación** (o, como mínimo, un esquema con rol y credenciales separados) y una
  **base separada de plataforma**. Las migraciones de una aplicación no modifican la base de otra.
- **Sin claves foráneas entre bases.** Las referencias se guardan como identificadores + snapshot de
  los datos necesarios o se resuelven por contrato.
- **Migraciones versionadas** en el repositorio de cada aplicación; nunca automáticas al arrancar en
  entornos desplegados. Estrategia expand/contract; los backfills van por tenant y con backup.
- Los identificadores siguen siendo locales a cada aplicación. La plataforma mapea, no reescribe.
- **Catálogos de referencia** (países, estados, municipios, monedas, tipos de cambio, feriados, etc.)
  deben ser propiedad de la plataforma o de un servicio compartido versionado. Las copias locales se
  sincronizan y se cachean; no se crean tablas nacionales duplicadas sin decisión.
- Los datos personales, salariales, legales y financieros se clasifican y se manejan según la
  aplicación. Un dato de una aplicación no se copia al plano de control sin una necesidad contractual
  y una base legal.
- La retención y residencia se aprueban por tipo de dato y jurisdicción; el borrado seguro es
  irreversible y auditado.

---

## 8. Entrega, entornos y operación

- **Stage** es un entorno preproductivo con datos sintéticos, acceso restringido y sin autorización
  de producción. **Producción** requiere gate explícito del propietario.
- El objetivo de stage es un único droplet con Docker Compose y reverse proxy, detallado en
  [docs/SINGLE_DROPLET_PLAN.md](docs/SINGLE_DROPLET_PLAN.md). Es una propuesta; no se ejecuta en este
  PR.
- Imágenes versionadas por SHA; migraciones en un paso separado; health checks; arranque sin
  secretos por defecto; fallo cerrado ante configuración inválida.
- Observabilidad mínima: health, logs correlacionados, métricas internas, alertas y pruebas de
  restauración. El nivel de SLO y alertas se ratifica por el propietario.
- Los respaldos y las pruebas de restauración son parte del gate de stage y de producción.
- Los cambios de infraestructura y de esquema se registran en ADR y en un runbook; no se improvisan
  en producción.

---

## 9. Política de ramas, Pull Requests y merge

Esta política aplica a todos los cambios, incluidos documentación, configuración y arreglos de una
línea.

1. `main` es la rama principal. Está protegida por un ruleset activo: Pull Request obligatorio, una
   aprobación requerida, bloqueo de actualizaciones directas, force-push y borrado.
2. El auto-merge está **desactivado** a nivel de repositorio.
3. El único bypass configurado es el usuario `acamposve`, limitado a la regla de Pull Request. No
   hay bypass para organizaciones, equipos, integraciones, roles de repositorio ni agentes.
4. Todo cambio entra por una rama desde `main` y un Pull Request. No se hace push directo a `main`.
5. El propietario es el único que revisa y hace merge. Ningún agente de IA ni automatización hace
   merge, aprueba su propio PR ni cierra un PR.
6. Un PR debe describir el cambio, sus riesgos, la evidencia ejecutada y el impacto en tenancy,
   seguridad, datos, flags y despliegue. Si no hay pruebas, se dice explícitamente.
7. El CI debe estar verde antes del merge. En esta fundación todavía no hay checks de estado
   obligatorios en el ruleset; la exigencia de CI verde es política operativa hasta que se configuren
   `required_status_checks`.
8. Un PR no se mergea automáticamente por pasar CI. El merge es manual y espera la revisión del
   propietario.
9. No se reescribe historial en ramas compartidas ni se hace force-push.
10. Un merge a `main` no despliega por sí solo. El despliegue es un paso separado, manual o
    explícitamente autorizado.

---

## 10. Gobierno de decisiones

- Las decisiones de arquitectura, seguridad, tenancy, identidad, flags, datos y despliegue se
  registran como ADR en [docs/adr/](docs/adr/README.md) con contexto, decisión y
  consecuencias.
- El propietario aprueba o rechaza. Un agente puede proponer, nunca aprobar.
- Las decisiones abiertas se listan en el documento correspondiente y bloquean sólo el trabajo que
  depende de ellas; no se inventan valores regulatorios, comerciales o de privacidad.
- Esta constitución se modifica por PR y queda registrada en el historial de enmiendas.
- Las apps mantienen sus propias constituciones y ADR. Cualquier conflicto con esta constitución se
  eleva al propietario antes de implementar.

---

## 11. Relación con los proyectos existentes

| Proyecto | Repositorio | Constitución / gobierno vigente | Veredicto de stage |
|---|---|---|---|
| Ávila ERP | `acamposve/avila-erp` | `docs/decisions/` y ADR propias | BLOQUEADA |
| BP Laboral | `acamposve/bp-laboral` | `constitution.md` (v2, con enmiendas A-001…A-008) | CONDICIONAL |
| Convenciones | `acamposve/convencion-aspire-ai` | `docs/constitution.md` y ADR propias | LISTA (condiciones de plataforma y producción pendientes) |

La auditoría de stage y los hallazgos concretos están en [docs/AUDIT_STAGE.md](docs/AUDIT_STAGE.md).
La matriz de extracción está en [docs/COMMON_EXTRACTION_MATRIX.md](docs/COMMON_EXTRACTION_MATRIX.md).

---

## 12. Decisiones abiertas al fundar la plataforma

No se resuelven en este PR:

1. **Modelo de tenant de Convenciones:** ¿se añade `tenant_id` a su modelo o se acepta `company` como
   tenant local? Impacta RLS, identidad y migraciones.
2. **RLS en BP Laboral:** implementar RLS real o aprobar formalmente un control compensatorio. Los
   filtros EF no son defensa en profundidad suficiente para el objetivo de plataforma.
3. **Identidad común:** OIDC propio, proveedor externo o federación entre aplicaciones; cómo se
   vinculan cuentas locales, roles y sesiones.
4. **Propiedad de catálogos:** país, estado, municipio, moneda y tipo de cambio; qué app los consume y
   con qué frecuencia.
5. **Contrato de flags/entitlements:** forma exacta del API, caché, invalidación y permisos.
6. **Contenedores de Ávila ERP y BP Laboral:** Dockerfile, compose, proxy, health, backups y
   migraciones.
7. **Rol de Supabase en stage y producción:** mantenerlo como dependencia externa o migrar a
   Postgres/Storage propios en el droplet.
8. **Facturación de suscripciones y límites:** fuera del alcance fundacional; requiere ADR.
9. **Licencia del código:** pendiente de decisión del propietario.

---

## 13. Enmiendas

| Versión | Fecha | Cambio |
|---|---|---|
| 0.1.0 | 2026-12-27 | Documento fundacional del repositorio y del PR #1 |
| 0.1.1 | 2026-12-27 | Enlaces a los ADR fundacionales y estado actualizado tras el merge del PR #1 |
