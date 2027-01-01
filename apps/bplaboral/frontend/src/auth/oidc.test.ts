import { describe, expect, it } from "vitest";

import { createOidcClient, readOidcConfig } from "./oidc";

const CONFIG = {
  authority: "https://identity.example.test",
  clientId: "bplaboral-web",
  redirectUri: "https://stage.example.test/bplaboral/app/auth/callback",
};

class MemoryStorage {
  private readonly entries = new Map<string, string>();

  getItem(key: string): string | null {
    return this.entries.get(key) ?? null;
  }

  setItem(key: string, value: string): void {
    this.entries.set(key, value);
  }

  removeItem(key: string): void {
    this.entries.delete(key);
  }
}

function base64Url(value: object): string {
  return btoa(JSON.stringify(value)).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

function fakeIdToken(nonce: string): string {
  return [
    base64Url({ alg: "RS256", typ: "JWT" }),
    base64Url({
      iss: `${CONFIG.authority}/`,
      aud: CONFIG.clientId,
      nonce,
    }),
    "synthetic-signature",
  ].join(".");
}

describe("platform OIDC SPA client", () => {
  it("keeps the local flow when no OIDC settings are present", () => {
    expect(readOidcConfig({} as ImportMetaEnv)).toBeNull();
  });

  it("rejects a partial OIDC configuration", () => {
    expect(() =>
      readOidcConfig({ VITE_OIDC_AUTHORITY: CONFIG.authority } as ImportMetaEnv),
    ).toThrow(/VITE_OIDC_CLIENT_ID/);
  });

  it("starts an authorization-code flow with PKCE and nonce", async () => {
    const storage = new MemoryStorage();
    let navigated = "";
    const client = createOidcClient(CONFIG, {
      storage,
      navigate: (url) => {
        navigated = url;
      },
    });

    await client.signIn();

    const authorization = new URL(navigated);
    expect(authorization.origin).toBe(CONFIG.authority);
    expect(authorization.pathname).toBe("/connect/authorize");
    expect(authorization.searchParams.get("client_id")).toBe(CONFIG.clientId);
    expect(authorization.searchParams.get("response_type")).toBe("code");
    expect(authorization.searchParams.get("redirect_uri")).toBe(CONFIG.redirectUri);
    expect(authorization.searchParams.get("code_challenge_method")).toBe("S256");
    expect(authorization.searchParams.get("code_challenge")).toBeTruthy();
    expect(authorization.searchParams.get("state")).toBeTruthy();
    expect(authorization.searchParams.get("nonce")).toBeTruthy();
    expect(storage.getItem("bplaboral.oidc.pkce")).toContain("verifier");
  });

  it("exchanges the code, validates the nonce and returns the access token", async () => {
    const storage = new MemoryStorage();
    let authorizeUrl = "";
    const signInClient = createOidcClient(CONFIG, {
      storage,
      navigate: (url) => {
        authorizeUrl = url;
      },
    });
    await signInClient.signIn();
    const pending = JSON.parse(storage.getItem("bplaboral.oidc.pkce")!) as {
      state: string;
      nonce: string;
    };

    const captured: { request: URLSearchParams | null } = { request: null };
    const callbackClient = createOidcClient(CONFIG, {
      storage,
      fetch: async (_input, init) => {
        captured.request = new URLSearchParams(String(init?.body));
        return new Response(
          JSON.stringify({
            access_token: "synthetic-access-token",
            id_token: fakeIdToken(pending.nonce),
          }),
          { status: 200, headers: { "Content-Type": "application/json" } },
        );
      },
    });

    const tokens = await callbackClient.completeAuthRedirect(
      `${CONFIG.redirectUri}?code=synthetic-code&state=${encodeURIComponent(pending.state)}`,
    );

    expect(tokens?.accessToken).toBe("synthetic-access-token");
    expect(captured.request?.get("grant_type")).toBe("authorization_code");
    expect(captured.request?.get("code")).toBe("synthetic-code");
    expect(captured.request?.get("code_verifier")).toBeTruthy();
    expect(storage.getItem("bplaboral.oidc.pkce")).toBeNull();
    expect(new URL(authorizeUrl).searchParams.get("state")).toBe(pending.state);
  });

  it("rejects a callback whose nonce does not match", async () => {
    const storage = new MemoryStorage();
    const signInClient = createOidcClient(CONFIG, {
      storage,
      navigate: () => {},
    });
    await signInClient.signIn();
    const pending = JSON.parse(storage.getItem("bplaboral.oidc.pkce")!) as {
      state: string;
    };

    const callbackClient = createOidcClient(CONFIG, {
      storage,
      fetch: async () =>
        new Response(
          JSON.stringify({
            access_token: "synthetic-access-token",
            id_token: fakeIdToken("wrong-nonce"),
          }),
          { status: 200, headers: { "Content-Type": "application/json" } },
        ),
    });

    await expect(
      callbackClient.completeAuthRedirect(
        `${CONFIG.redirectUri}?code=synthetic-code&state=${encodeURIComponent(pending.state)}`,
      ),
    ).rejects.toThrow(/nonce/);
    expect(storage.getItem("bplaboral.oidc.pkce")).toBeNull();
  });

  it("ignores an unrelated URL", async () => {
    const client = createOidcClient(CONFIG, { storage: new MemoryStorage() });
    await expect(
      client.completeAuthRedirect("https://stage.example.test/other"),
    ).resolves.toBeNull();
  });
});
