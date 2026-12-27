const SOURCE_LABELS: Record<string, string> = {
  effective: "Efectivo",
  kill_switch: "Kill switch",
  tenant_status: "Estado del tenant",
  plan: "Plan",
  plan_entitlement: "Entitlement del plan",
  tenant_entitlement: "Concesión del tenant",
  feature_definition: "Definición de feature",
  feature_flag: "Flag del tenant",
  evaluation: "Evaluación",
};

const REASON_LABELS: Record<string, string> = {
  allowed: "Permitido",
  kill_switch_active: "Kill switch activo",
  tenant_not_active: "Tenant no activo",
  plan_missing: "Sin plan",
  plan_entitlement_missing: "Capacidad fuera del plan",
  tenant_entitlement_missing: "Sin concesión del tenant",
  tenant_entitlement_inactive: "Concesión vencida o inactiva",
  feature_definition_missing: "Feature no definida",
  feature_disabled: "Feature deshabilitada",
  evaluation_fact_missing: "Información de evaluación incompleta",
};

export function describeSource(source: string): string {
  return SOURCE_LABELS[source] ?? "Desconocido";
}

export function describeReason(reason: string): string {
  return REASON_LABELS[reason] ?? reason;
}

export function onOff(value: boolean): string {
  return value ? "ON" : "OFF";
}

export function formatTimestamp(value: string | null | undefined): string {
  if (!value) {
    return "—";
  }

  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }

  return `${new Intl.DateTimeFormat("es-VE", {
    dateStyle: "medium",
    timeStyle: "short",
    timeZone: "UTC",
  }).format(date)} UTC`;
}

export function formatWindow(start: string | null, end: string | null): string {
  if (!start && !end) {
    return "Sin vigencia registrada";
  }

  return `${formatTimestamp(start)} → ${formatTimestamp(end)}`;
}
