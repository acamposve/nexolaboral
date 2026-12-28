# F0.9 — Riesgos y limitaciones

Estado: verificado en el PR #11 (`feat/f1-audit-binding-and-stage-preflight`). Registra qué se
probó, qué queda pendiente y qué riesgos acepta esta fase de preparación de F1.

## Qué se implementó y verificó

| Área | Implementación | Verificación |
|---|---|---|
| Binding del cursor de auditoría | `AdminAuditEndpoints.ListChangesAsync` ahora hace binding manual de la query (strings crudos + `TryParse`): parámetros duplicados o malformados (`occurredAfter`/`occurredBefore`/`cursorId`/`tenantId`/`limit`) responden 400 con códigos consistentes (`invalid_audit_filter`, `invalid_audit_window`, `invalid_audit_cursor`, `invalid_limit`) en lugar del 500 de binding automático de ASP.NET | Test de integración nuevo `Audit_changes_rejects_malformed_and_duplicated_query_parameters_with_400` con 10 casos (2 duplicados, 4 malformados, 3 límites inválidos, 1 cursor sin ventana); suite de integración PG18 22/22 |
| Preflight de stage (subredes e IPv6) | `deploy/stage-f1/validate-env.sh`: documentado y probado que las subredes privadas de Docker/Caddy (`172.17/16`, `172.18/16`, `10.x`, `192.168.x`) son legítimas y pasan; IPv6 ahora se acepta con validación estructural (grupos hex, `::` a lo sumo una vez, ≤ 8 grupos, grupos de 1-4 hex); forma IPv4-mapeada (`::ffff:1.2.3.4`) rechazada con mensaje claro | 15 fixtures probados: IPv4 docker (172.18.0.5, 172.17.0.2, 10.0.0.5, 192.168.1.10) pasan; IPv6 válidas (fd00::5, fe80::1, ::1, 2001:db8::10, forma completa, lista mixta) pasan; inválidas (fd00:::5, 12345::, gg00::1, 9 grupos, 3 grupos) fallan; rangos (0.0.0.0/0, 172.18.0.0/16) siguen rechazados. `FORWARDED_HEADERS.md` actualizado |
| Handoff de auditoría externa | `docs/AUDIT_HANDOFF.md`: lista exacta de archivos críticos por capa (migraciones/roles, Security, Endpoints, Infrastructure, SDKs, compose/Caddy/guardas, OpenAPI), invariantes a atacar por archivo, documentos de contrato de contexto y alcance fuera de la auditoría | Documento de handoff; el auditor externo parte de él para la revisión intensa |

Resultados de la verificación de este PR (local, misma matriz que CI):

- `dotnet build NexoLaboral.slnx -c Release -warnaserror`: 0 warnings, 0 errores.
- `dotnet format --verify-no-changes`: sin cambios.
- Unit tests plataforma: 30/30.
- SDK .NET unit tests: 13/13.
- Integration tests contra PostgreSQL 18 (Docker): 22/22 (21 previos + 1 nuevo).
- OpenAPI (Redocly 1.34.4, `--skip-rule=operation-4xx-response`): válida (2 warnings cosméticos
  preexistentes).
- `docker compose -f deploy/compose.stage.yml config --quiet`: válido.
- Dashboard: `npm ci` + `vite build` OK; Vitest 10/10.
- SDK TypeScript: `npm ci` desde el lockfile + `tsc --noEmit` OK; Vitest 7/7.

## Pendientes y riesgos aceptados

1. **La validación IPv6 de `validate-env.sh` es estructural, no semántica.** Acepta formas no
   canónicas (p. ej. `2001:0db8:0000:...` con ceros a la izquierda, o `::` en posiciones que
   .NET normalizaría); .NET las parsea igual, así que el riesgo es cosmético, no de seguridad.
   La forma IPv4-mapeada (`::ffff:1.2.3.4`) se rechaza a propósito: usar la IPv4 explícita.
2. **El binding manual es específico de `/v1/admin/changes`.** Otros endpoints con query
   parameters tipados (si los hubiera) seguirían con el binding automático de ASP.NET; el 500
   por parámetros duplicados sólo está corregido donde se documentó el problema. Generalizarlo
   a un middleware global quedó fuera de alcance de este PR.
3. **El test de binding malformado no cubre combinaciones con datos.** Los 10 casos prueban
   rechazo en frío (sin filas); no se verifica que un request válido con cursor siga paginando
   igual tras el cambio de binding (lo cubren los tests de paginación existentes de F0.4/F0.7/
   F0.8, que pasan sin cambios).
4. **`AUDIT_HANDOFF.md` es un mapa, no la auditoría.** La revisión intensa con el auditor
   externo es un paso posterior; este PR sólo deja el mapa de archivos críticos y los
   invariantes a atacar. Los hallazgos se registrarán en su propio documento.
5. **CI del PR #11: 8/8 jobs success** (run #22 sobre dd89d66: build+unit, integration PG18,
   migrations, dashboard, SDK .NET, SDK TS, Redocly, compose config). Queda pendiente sólo la
   revisión y el merge manual por parte del propietario.
6. **Heredado de F0.8:** `validate-env.sh` es guarda de proceso (no hook de compose); el test de
   filtros combinados usa datos sintéticos; el plan de Convenciones es contrato, no
   implementación.
7. **Heredado de F0.7:** análisis de planes de auditoría con datos sintéticos (sin `pgbench`);
   paquete `deploy/stage-f1/` plantilla no probada contra un stage real con TLS.
8. **Heredado de F0.5:** KnownProxies estático y manual; validación del pase de IP manual en
   stage; sin reintento ante 429 en los SDKs.
9. **Heredado de F0.4:** el SDK .NET no distingue cancelación del llamador de timeout; la caché
   del SDK es por capability, no por (app, tenant).
