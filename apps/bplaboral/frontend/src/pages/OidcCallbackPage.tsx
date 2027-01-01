import { useEffect, useRef, useState } from "react";

import Typography from "@mui/material/Typography";
import { useNavigate } from "react-router";

import { exchangeOidcSession } from "../api/session";
import { createOidcClient, readOidcConfig } from "../auth/oidc";
import { AuthScreen } from "../components/AuthScreen";
import { Banner } from "../components/Status";
import { useSession } from "../session/SessionContext";

/**
 * Consumes the OIDC authorization-code callback, validates state/nonce, exchanges the code with
 * PKCE, and converts the platform access token into the local cookie session.
 */
export function OidcCallbackPage() {
  const [error, setError] = useState<string | null>(null);
  const navigate = useNavigate();
  const { refresh } = useSession();
  const started = useRef(false);

  useEffect(() => {
    if (started.current) {
      return;
    }
    started.current = true;

    void (async () => {
      try {
        const config = readOidcConfig();
        if (config === null) {
          throw new Error("El inicio de sesión con la plataforma no está configurado.");
        }

        const tokens = await createOidcClient(config).completeAuthRedirect(window.location.href);
        if (tokens === null) {
          throw new Error("La respuesta del proveedor de identidad no contiene un código.");
        }

        await exchangeOidcSession(tokens.accessToken);
        await refresh();
        navigate("/panel", { replace: true });
      } catch (cause) {
        setError(
          cause instanceof Error
            ? cause.message
            : "No se pudo completar el inicio de sesión con la plataforma.",
        );
      }
    })();
  }, [navigate, refresh]);

  return (
    <AuthScreen
      titleId="oidc-callback-titulo"
      eyebrow="Plataforma NexoLaboral"
      title="Completando inicio de sesión"
      lede="Estamos verificando la respuesta del proveedor de identidad y abriendo su sesión local."
      points={[
        "El código de autorización se canjea con PKCE.",
        "El nonce y el emisor se validan antes de abrir la sesión.",
        "El token de acceso no se guarda en el navegador.",
      ]}
    >
      {error ? (
        <Banner tone="error">{error}</Banner>
      ) : (
        <Typography role="status">Verificando identidad…</Typography>
      )}
    </AuthScreen>
  );
}
