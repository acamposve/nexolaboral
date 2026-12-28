# F0.12 — Riesgos y limitaciones (cierre de auditoría, borde y handoff de Convenciones)

Estado: rama `feat/f1-stage-dry-run-and-convenciones-handoff`, PR #14 hacia `main` en el
repositorio exacto `acamposve/nexolaboral-platform`. Prepara F1 sin tocar
`convencion-aspire-ai`, `avila-erp` ni `bp-laboral`; respeta `CONSTITUTION.md`, ADR-001..ADR-004
y el modelo de roles de `docs/DB_ROLES.md`.

## Qué se implementó y verificó

| Área | Implementación | Verificación |
|---|---|---|
| Cierre de auditoría | `docs/CLAUDE_AUDIT_FINDINGS.md` confirma que H-01..H-09 quedaron resueltos en el PR #13 (merge `518d3f8`) y documenta el estado de las tres discrepancias | Revisión documental; test de idempotencia expirada agregado en `AdminIntegrationTests` |
| Idempotencia expirada | El test `Expired_idempotency_key_does_not_rehydrate_the_old_response` vence la fila vía rol migrador respetando la constraint `expires_at > created_at` y comprueba que el reintento crea un tenant nuevo, sin `Idempotency-Replayed` y con nueva auditoría | Integration tests PostgreSQL 18: 29/29 |
| Verificación de borde admin | `deploy/stage-f1/verify-admin-allowlist.sh` levanta Caddy con la Caddyfile real y un upstream de prueba; verifica 403 desde IP no permitida y 200/upstream desde IP autorizada, sin tokens ni secretos | Script local OK; agregado como paso del job `compose-config` en CI; documentado en `SMOKE_CHECKLIST.md` §4, `FORWARDED_HEADERS.md` y `deploy/README.md` |
| Handoff de Convenciones | `docs/F1_CONVENCIONES_PR_HANDOFF.md` con prompt copiable, capability `convenciones.worker.process`, gate antes del claim, mapeo 1:1 `tenant↔company`, frenos locales, tests y criterios de aceptación | `docs/F1_CONVENCIONES_INTEGRATION_PLAN.md` alineado con el contrato real de kill switch (`reason`/`source`); sin tocar el repo de Convenciones |
| Preparación de F1 | Prerrequisitos de plataforma (tenant/mapeo, feature definition, plan, entitlement, flag, kill switch, token) y secuencia de activación documentados en el handoff | Revisión documental; el PR de Convenciones queda como siguiente paso |

## Matriz local (misma que CI, HEAD final de la rama)

- `dotnet build NexoLaboral.slnx -c Release -warnaserror`: 0 warnings, 0 errores.
- `dotnet format NexoLaboral.slnx --verify-no-changes`: sin cambios.
- Unit tests plataforma: 37/37.
- SDK .NET unit tests: 16/16.
- Integration tests PostgreSQL 18 (Docker): 29/29.
- OpenAPI (Redocly 1.34.4, `--skip-rule=operation-4xx-response`): válida (2 warnings cosméticos
  preexistentes: `info-license`, `no-server-example.com`).
- `docker compose -f deploy/compose.stage.yml config --quiet`: válido.
- `caddy validate` local (Caddy 2.8.4, allowlist default y personalizada): válido.
- `sh deploy/stage-f1/verify-admin-allowlist.sh`: 403 desde IP no permitida y 200 desde IP
  autorizada (upstream de prueba).
- Dashboard: `npm ci`, `npm run build` y `npm test` OK; Vitest 10/10.
- SDK TypeScript: `npm ci`, `tsc --noEmit` y Vitest OK; 10/10.
- `bash deploy/stage-f1/validate-env.sh --self-test`: 31/31 fixtures de IP.

CI del PR #14: **8/8 jobs success** en el run
[#52401380995](https://github.com/acamposve/nexolaboral-platform/actions/runs/52401380995) sobre el
commit de código `bbdb14e` (build+unit, integration PG18, migrations, dashboard, SDK .NET, SDK TS,
Redocly, compose config + self-test + verificación de allowlist admin). El commit de cierre de
documentación no cambia código y re-ejecuta la misma matriz.

## Pendientes y riesgos aceptados

1. **El handoff de Convenciones es un contrato, no la implementación.** El PR en
   `convencion-aspire-ai` todavía debe integrar el SDK, implementar el gate del worker y aportar
   la evidencia. Este repositorio no modifica el repo de la app.
2. **Capability y token del piloto dependen del owner.** `convenciones.worker.process`, el tenant
   con mapeo 1:1, el plan, entitlement, flag, kill switch y el token `v1.*` deben provisionarse en
   stage antes de aceptar el PR de Convenciones. Si faltan, el worker debe fallar cerrado.
3. **Idempotencia expirada: alcance del test.** El test cubre la reutilización perezosa de una
   clave vencida; el scheduling del `IdempotencyRetentionJob` sigue sin test de timer (heredado de
   F0.3). El SQL de purgado y la semántica de expiración están cubiertos.
4. **Verificación de borde admin en stage real.** El script automatiza la conducta de Caddy en
   red host con un upstream de prueba; TLS real, allowlist de la IP del operador y observación del
   borde en el droplet siguen siendo pasos manuales del checklist de stage.
5. **Default de admin en loopback.** `PLATFORM_ADMIN_ALLOWED_IPS=127.0.0.1 ::1` mantiene
   fail-closed; para usar admin/dashboard remoto hay que agregar la IP de egreso del operador.
6. **Discrepancias de roles aceptadas.** `platform.tenants` global sin RLS y el GUC
   `app.tenant_id` como defensa en profundidad siguen siendo riesgos aceptados y documentados; no
   hay cambio de modelo en este PR. Ver `docs/CLAUDE_AUDIT_FINDINGS.md`.
7. **SDKs con alineación manual.** No hay generación de stubs desde OpenAPI; los contratos se
   mantienen a mano y con tests. Generar clientes desde la spec queda para F1/F2.
8. **Rate limiting y demás riesgos heredados.** Particiones en memoria, ventana fija, tráfico
   autenticado sin política de grupo, ejemplos OpenAPI estáticos y `42501` como 500 se mantienen
   como riesgos documentados de F0.11/F0.3; este PR no los cambia.
9. **Caddy de borde y puertos del script.** `verify-admin-allowlist.sh` requiere Docker, curl,
   python3 y los puertos 8080/18080 libres; en CI el job es aislado y pasó. Si el entorno local
   ocupa uno de esos puertos, el script falla explícitamente en lugar de dar un falso verde.
