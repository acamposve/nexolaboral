import { useEffect, useState } from "react";

import Button from "@mui/material/Button";
import Link from "@mui/material/Link";
import Typography from "@mui/material/Typography";
import { Link as RouterLink, useNavigate } from "react-router";

import { ApiError, signIn } from "../api/session";
import { createOidcClient, readOidcConfig } from "../auth/oidc";
import type { OidcConfig } from "../auth/oidc";
import { AuthScreen } from "../components/AuthScreen";
import { Banner } from "../components/Status";
import { PasswordField, TextField } from "../components/forms/Fields";
import { useSession } from "../session/SessionContext";

export function SignInPage() {
  const [email, setEmail] = useState("");
  const [credential, setCredential] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const navigate = useNavigate();
  const { session, refresh } = useSession();
  let oidcConfig: OidcConfig | null = null;
  let oidcConfigurationError: string | null = null;
  try {
    oidcConfig = readOidcConfig();
  } catch (cause) {
    oidcConfigurationError =
      cause instanceof Error ? cause.message : "La configuración OIDC está incompleta.";
  }

  useEffect(() => {
    if (session) navigate("/panel", { replace: true });
  }, [navigate, session]);

  async function handleSubmit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      await signIn(email, credential);
      await refresh();
      navigate("/panel", { replace: true });
    } catch (cause) {
      setError(cause instanceof ApiError ? cause.message : "No se pudo iniciar sesión.");
    } finally {
      setSubmitting(false);
    }
  }

  async function handleOidcSignIn() {
    setError(null);
    if (oidcConfig === null) {
      setError("El inicio de sesión con la plataforma no está configurado.");
      return;
    }

    setSubmitting(true);
    try {
      await createOidcClient(oidcConfig).signIn();
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "No se pudo iniciar el inicio de sesión con la plataforma.",
      );
      setSubmitting(false);
    }
  }

  return (
    <AuthScreen
      titleId="sesion-titulo"
      eyebrow="Mesa de trabajo"
      title="Iniciar sesión"
      lede="Compensación, estructura y desempeño en una sola mesa. El servidor resuelve el tenant y calcula cada cifra; la interfaz solo la presenta."
      points={[
        "Nómina, bandas y resultados con cálculo en servidor.",
        "Contexto de empresa resuelto desde la sesión, nunca desde el navegador.",
        "Datos sintéticos y accesibilidad WCAG 2.2 AA.",
      ]}
    >
      <Typography variant="h2" component="h2" sx={{ mb: 2 }}>
        Acceso
      </Typography>
      {error ? <Banner tone="error">{error}</Banner> : null}
      {oidcConfigurationError ? <Banner tone="error">{oidcConfigurationError}</Banner> : null}
      {oidcConfig ? (
        <>
          <Button
            type="button"
            variant="contained"
            fullWidth
            disabled={submitting}
            onClick={() => void handleOidcSignIn()}
            sx={{ mb: 2 }}
          >
            {submitting ? "Conectando…" : "Ingresar con NexoLaboral"}
          </Button>
          <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
            O use una cuenta local de contingencia.
          </Typography>
        </>
      ) : null}
      <form onSubmit={handleSubmit} noValidate>
        <TextField
          id="email"
          name="email"
          label="Correo electrónico"
          type="email"
          autoComplete="username"
          required
          value={email}
          onChange={setEmail}
          disabled={submitting}
        />
        <PasswordField
          id="credential"
          name="credential"
          label="Contraseña"
          hint="Use credenciales sintéticas de prueba únicamente."
          autoComplete="current-password"
          required
          value={credential}
          onChange={setCredential}
          disabled={submitting}
        />
        <Button type="submit" variant="contained" fullWidth disabled={submitting} sx={{ mt: 1 }}>
          {submitting ? "Ingresando…" : "Ingresar"}
        </Button>
      </form>
      <Typography variant="body2" color="text.secondary" sx={{ mt: 2 }}>
        ¿No tiene una cuenta?{" "}
        <Link component={RouterLink} to="/registro">
          Cree una cuenta de prueba
        </Link>
        .
      </Typography>
    </AuthScreen>
  );
}
