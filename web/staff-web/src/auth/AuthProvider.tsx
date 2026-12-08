import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import type { User } from 'oidc-client-ts';
import { userManager } from './config';
import { toRoles } from './roles';

/** Стан автентифікації для компонентів. */
interface AuthState {
  user: User | null;
  roles: string[];
  loading: boolean;
  /** Триває вихід: автоматичний повторний вхід вимкнено, щоб не перервати перехід на end_session. */
  signingOut: boolean;
  login: () => Promise<void>;
  logout: () => Promise<void>;
}

const Ctx = createContext<AuthState | null>(null);

/** Постачальник стану входу: підвантажує користувача зі сховища та слухає оновлення токенів. */
export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<User | null>(null);
  const [loading, setLoading] = useState(true);
  const [signingOut, setSigningOut] = useState(false);

  useEffect(() => {
    void userManager.getUser().then((u) => {
      setUser(u && !u.expired ? u : null);
      setLoading(false);
    });
    const onLoaded = (u: User) => setUser(u);
    const onUnloaded = () => setUser(null);
    userManager.events.addUserLoaded(onLoaded);
    userManager.events.addUserUnloaded(onUnloaded);
    return () => {
      userManager.events.removeUserLoaded(onLoaded);
      userManager.events.removeUserUnloaded(onUnloaded);
    };
  }, []);

  const login = useCallback(() => userManager.signinRedirect(), []);
  const logout = useCallback(async () => {
    setSigningOut(true);
    try {
      await userManager.signoutRedirect();
    } catch (e) {
      await userManager.removeUser();
      setSigningOut(false);
      throw e;
    }
  }, []);
  const value = useMemo<AuthState>(
    () => ({ user, roles: toRoles(user?.profile?.role), loading, signingOut, login, logout }),
    [user, loading, login, logout],
  );
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

/** Хук доступу до стану входу. */
export function useAuth(): AuthState {
  const v = useContext(Ctx);
  if (!v) throw new Error('useAuth must be used inside AuthProvider');
  return v;
}
