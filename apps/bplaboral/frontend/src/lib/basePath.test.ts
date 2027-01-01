import { describe, expect, it } from "vitest";

import { normalizeBasePath } from "./basePath";

describe("normalizeBasePath", () => {
  it("defaults to the SPA mount", () => {
    expect(normalizeBasePath(undefined)).toBe("/app/");
  });

  it("adds leading and trailing slashes", () => {
    expect(normalizeBasePath("bplaboral/app")).toBe("/bplaboral/app/");
    expect(normalizeBasePath("/bplaboral/app/")).toBe("/bplaboral/app/");
  });

  it("keeps the root mount", () => {
    expect(normalizeBasePath("/")).toBe("/");
  });
});
