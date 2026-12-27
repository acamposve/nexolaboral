import { describe, expect, it } from "vitest";

import { describeReason, describeSource, formatTimestamp, formatWindow, onOff } from "./format";

describe("dashboard formatting", () => {
  it("maps evaluation sources to operator labels", () => {
    expect(describeSource("kill_switch")).toBe("Kill switch");
    expect(describeSource("feature_flag")).toBe("Flag del tenant");
    expect(describeSource("unknown")).toBe("Desconocido");
  });

  it("maps evaluation reasons", () => {
    expect(describeReason("feature_disabled")).toBe("Feature deshabilitada");
    expect(describeReason("tenant_entitlement_inactive")).toBe("Concesión vencida o inactiva");
    expect(describeReason("some_future_reason")).toBe("some_future_reason");
  });

  it("formats boolean states and timestamps", () => {
    expect(onOff(true)).toBe("ON");
    expect(onOff(false)).toBe("OFF");
    expect(formatTimestamp(null)).toBe("—");
    expect(formatTimestamp("2026-12-27T12:00:00Z")).toContain("2026");
    expect(formatTimestamp("2026-12-27T12:00:00Z")).toContain("UTC");
    expect(formatWindow(null, null)).toBe("Sin vigencia registrada");
  });
});
