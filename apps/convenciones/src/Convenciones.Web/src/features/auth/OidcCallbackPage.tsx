import { Navigate } from 'react-router-dom';
import { LoadingScreen } from '../../components/LoadingScreen';
import { useSession } from './SessionProvider';
import { UnauthorizedPage } from './UnauthorizedPage';

/**
 * The OIDC redirect URI route. SessionProvider consumes the code and exchanges it before this
 * component reads the resulting session; from here the user continues to the application or back to
 * the login screen with the error code.
 */
export function OidcCallbackPage() {
  const { status } = useSession();

  if (status === 'loading') {
    return <LoadingScreen label="Completando inicio de sesión…" />;
  }

  if (status === 'authenticated') {
    return <Navigate to="/documents" replace />;
  }

  if (status === 'unauthorized') {
    return <UnauthorizedPage />;
  }

  return <Navigate to="/login" replace />;
}
