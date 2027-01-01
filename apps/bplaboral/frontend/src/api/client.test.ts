import { describe, expect, it } from "vitest";

import { resolveApiBaseUrl } from "./client";

describe("resolveApiBaseUrl", () => {
  it("keeps the same-origin root when no prefix is configured", () => {
    expect(resolveApiBaseUrl(undefined, "https://stage.example.test")).toBe(
      "https://stage.example.test",
    );
  });

  it("joins a relative subpath prefix to the origin", () => {
    expect(resolveApiBaseUrl("/bplaboral", "https://stage.example.test")).toBe(
      "https://stage.example.test/bplaboral",
    );
    expect(resolveApiBaseUrl("bplaboral/", "https://stage.example.test")).toBe(
      "https://stage.example.test/bplaboral",
    );
  });

  it("accepts an absolute API base", () => {
    expect(resolveApiBaseUrl("https://api.example.test/", "https://stage.example.test")).toBe(
      "https://api.example.test",
    );
  });
});
