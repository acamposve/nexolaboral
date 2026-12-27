# Architecture Decision Records

Estado de los ADR fundacionales de NexoLaboral Platform. Todos se proponen en el PR #2; la
aprobación corresponde al propietario y se registra al hacer merge.

| ADR | Título | Estado | Implementación F0 |
|---|---|---|---|
| [ADR-001](ADR-001-identity-and-sessions.md) | Identidad y sesión sobre PostgreSQL/OIDC propio | Propuesto | `platform.users`, `platform.memberships`; puente de service token HMAC |
| [ADR-002](ADR-002-tenancy-and-rls.md) | Tenancy, mapeo de Convenciones y RLS/compensación de BP Laboral | Propuesto | `platform.tenants`, `platform.tenant_apps`, RLS del control plane |
| [ADR-003](ADR-003-entitlements-flags-kill-switches.md) | Contrato de entitlements, flags y kill switches | Propuesto | DDL, evaluador y `POST /v1/entitlements/evaluate` |
| [ADR-004](ADR-004-document-storage-and-reference-catalogs.md) | Almacenamiento documental y catálogos de referencia en PostgreSQL | Propuesto | DDL de catálogos; patrón documental documentado, no implementado |

Los ADR de este repositorio no sustituyen las constituciones de las aplicaciones. Gobiernan las
decisiones transversales de la plataforma.
