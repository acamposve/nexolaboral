# Architecture Decision Records

Estado de los ADR fundacionales de NexoLaboral Platform. Fueron aprobados con el merge del
PR #2; las extensiones F0.1 y F0.2 se proponen en los PR #3 y #4 y requieren la misma revisión del
propietario.

| ADR | Título | Estado | Implementación |
|---|---|---|---|
| [ADR-001](ADR-001-identity-and-sessions.md) | Identidad y sesión sobre PostgreSQL/OIDC propio | Aceptado (PR #2); F0.1/F0.2 | `platform.users`, `platform.memberships`; service token y operator token temporales |
| [ADR-002](ADR-002-tenancy-and-rls.md) | Tenancy, mapeo de Convenciones y RLS/compensación de BP Laboral | Aceptado (PR #2); F0.1/F0.2 | `platform.tenants`, `platform.tenant_apps`, RLS del control plane y rol admin |
| [ADR-003](ADR-003-entitlements-flags-kill-switches.md) | Contrato de entitlements, flags y kill switches | Aceptado (PR #2); F0.1/F0.2 | DDL, evaluador, `POST /v1/entitlements/evaluate`, API admin y auditoría |
| [ADR-004](ADR-004-document-storage-and-reference-catalogs.md) | Almacenamiento documental y catálogos de referencia en PostgreSQL | Aceptado (PR #2); F0.1/F0.2 | DDL + seed inicial y endpoints de catálogo; patrón documental no implementado |

Los ADR de este repositorio no sustituyen las constituciones de las aplicaciones. Gobiernan las
decisiones transversales de la plataforma.

## Referencias operativas

- [docs/DB_ROLES.md](../DB_ROLES.md): roles de runtime, RLS, privilegios, auditoría e idempotencia.
- [docs/OIDC_SESSION_CONTRACT.md](../OIDC_SESSION_CONTRACT.md): contrato propuesto de OIDC/sesión y
  reemplazo gradual de los puentes HMAC.
- [docs/F0_1_RISKS_AND_LIMITATIONS.md](../F0_1_RISKS_AND_LIMITATIONS.md): verificación y límites de
  la extensión F0.1.
- [docs/F0_2_RISKS_AND_LIMITATIONS.md](../F0_2_RISKS_AND_LIMITATIONS.md): verificación y límites de
  la extensión F0.2.
