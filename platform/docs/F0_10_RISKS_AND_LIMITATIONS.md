# F0.10 — Riesgos y limitaciones

Estado: verificado en el PR #12 (`chore/f1-claude-audit-pack-and-stage-prep`). Registra qué se
probó, qué queda pendiente y qué riesgos acepta esta fase de preparación de F1.

## Qué se implementó y verificó

| Área | Implementación | Verificación |
|---|---|---|
| Paquete de auditoría para Claude | `docs/CLAUDE_AUDIT_PROMPT.md`: prompt cerrado para el auditor externo con 6 ataques dirigidos (RLS y aislamiento de tenants, roles PostgreSQL y denegación por defecto, idempotencia y doble efecto, KnownProxies/IPv6 y falseo de IP, rate limiting y fail-closed, contrato OpenAPI y errores 400 de auditoría), reglas de conducción (contrato primero, mapa de `AUDIT_HANDOFF.md`, formato de hallazgo con archivo/línea/escenario/severidad) y checklist previo a la entrega | Documento de prompt; complementa `docs/AUDIT_HANDOFF.md` (mapa de archivos) sin modificarlo |
| Contrato OpenAPI de `/v1/admin/changes` | La respuesta 400 ahora enumera los códigos estables `invalid_audit_filter`, `invalid_audit_window`, `invalid_audit_cursor` e `invalid_limit` con su condición exacta, y agrega 4 ejemplos `application/problem+json` alineados con `AdminAuditEndpoints.cs` | Redocly 1.34.4 (`--skip-rule=operation-4xx-response`): válida (2 warnings cosméticos preexistentes: `info-license`, `no-server-example.com`) |
| Cobertura de fixtures IPv6 | `deploy/stage-f1/validate-env.sh --self-test`: 28 fixtures de los validadores `validate_ipv4`/`validate_ipv6` — IPv4 válidas (incluye subredes privadas Docker/Caddy), IPv4 inválidas (5 octetos, 256.x, 3 octetos, letra, vacíos), IPv6 válidas comprimidas/loopback (`::1`, `::`, `fd00::5`, `fe80::1`, `2001:db8::10`, forma completa, lista completa), IPv6 inválidas (`fd00:::5`, `12345::`, `gg00::1`, 9 grupos, 3 grupos, 7 grupos sin `::`, doble `::`, IPv4-mapeada `::ffff:1.2.3.4`) | `sh deploy/stage-f1/validate-env.sh --self-test`: 28/28 fixtures pasan; la validación normal contra `env.stage-f1.example` sigue rechazando los 10 placeholders como antes |
| Documentación de la guarda | `deploy/stage-f1/FORWARDED_HEADERS.md` y el encabezado de `validate-env.sh` documentan el modo `--self-test` | Documentación actualizada |

## Resultados de la verificación de este PR (local, misma matriz que CI)

- `dotnet build NexoLaboral.slnx -c Release -warnaserror`: 0 warnings, 0 errores.
- `dotnet format --verify-no-changes`: sin cambios.
- Unit tests plataforma: 30/30.
- SDK .NET unit tests: 13/13.
- Integration tests contra PostgreSQL 18 (Docker): 22/22.
- OpenAPI (Redocly 1.34.4, `--skip-rule=operation-4xx-response`): válida (2 warnings cosméticos
  preexistentes).
- `docker compose -f deploy/compose.stage.yml config --quiet`: válido.
- Dashboard: `npm ci` + `vite build` OK; Vitest 10/10.
- SDK TypeScript: `npm ci` desde el lockfile + `tsc --noEmit` OK; Vitest 7/7.
- Self-test de `validate-env.sh`: 28/28 fixtures de IP.

CI del PR #12: **8/8 jobs success** (run #23 sobre `ec89d09`: build+unit, integration PG18,
migrations, dashboard, SDK .NET, SDK TS, Redocly, compose config). Queda pendiente sólo la
revisión y el merge manual por parte del propietario.

## Pendientes y riesgos aceptados

1. **`CLAUDE_AUDIT_PROMPT.md` es el prompt, no la auditoría.** La revisión intensa con el
   auditor externo es un paso posterior; este PR deja el prompt cerrado y el mapa
   (`AUDIT_HANDOFF.md`) actualizado. Los hallazgos se registrarán en su propio documento.
2. **El self-test de `validate-env.sh` es un modo del script, no un job de CI.** Si se quiere
   blindar contra regresiones, agregar un paso `sh deploy/stage-f1/validate-env.sh --self-test`
   al job `compose-config` (o uno propio) de `.github/workflows/ci.yml`; quedó fuera de alcance
   para no ampliar la matriz de CI en este PR.
3. **La validación IPv6 sigue siendo estructural, no semántica** (heredado de F0.9): acepta formas
   no canónicas que .NET parsea igual; el riesgo es cosmético, no de seguridad. La forma
   IPv4-mapeada (`::ffff:1.2.3.4`) se rechaza a propósito.
4. **El binding manual es específico de `/v1/admin/changes`** (heredado de F0.9): otros endpoints
   con query parameters tipados seguirían con el binding automático de ASP.NET.
5. **Los ejemplos del OpenAPI son estáticos.** Los `examples` del 400 documentan los códigos
   estables pero no se validan contra la implementación en CI; la coherencia se mantiene por
   revisión y por los tests de integración de binding (`AdminIntegrationTests`).
6. **Heredado de F0.9:** el test de binding malformado no cubre combinaciones con datos;
   `AUDIT_HANDOFF.md` es un mapa, no la auditoría.
7. **Heredado de F0.8:** `validate-env.sh` es guarda de proceso (no hook de compose); el test de
   filtros combinados usa datos sintéticos; el plan de Convenciones es contrato, no
   implementación.
8. **Heredado de F0.7:** análisis de planes de auditoría con datos sintéticos (sin `pgbench`);
   paquete `deploy/stage-f1/` plantilla no probada contra un stage real con TLS.
9. **Heredado de F0.5:** KnownProxies estático y manual; validación del pase de IP manual en
   stage; sin reintento ante 429 en los SDKs.
10. **Heredado de F0.4:** el SDK .NET no distingue cancelación del llamador de timeout; la caché
    del SDK es por capability, no por (app, tenant).
