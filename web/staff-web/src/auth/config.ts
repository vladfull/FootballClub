import { UserManager, WebStorageStateStore } from 'oidc-client-ts';

/** Адреси та параметри OIDC-клієнта `staff-web`: authorization code + PKCE. */
export const oidcSettings = {
  authority: import.meta.env.VITE_AUTHORITY ?? 'http://localhost:5000',
  client_id: import.meta.env.VITE_CLIENT_ID ?? 'staff-web',
  redirect_uri: `${window.location.origin}/callback`,
  post_logout_redirect_uri: window.location.origin,
  response_type: 'code',
  scope: import.meta.env.VITE_SCOPE ?? 'openid profile email roles core.api analytics.api ticketing.api offline_access',
  automaticSilentRenew: true,
  userStore: new WebStorageStateStore({ store: window.sessionStorage }),
};

/** Єдиний менеджер користувача для застосунку. */
export const userManager = new UserManager(oidcSettings);

/** Базова адреса API (через Gateway). */
export const apiBase: string = import.meta.env.VITE_API_BASE ?? 'http://localhost:5000';

/** Адреса фан-порталу, куди кабінет відсилає вболівальника. */
export const fanPortalUrl: string = import.meta.env.VITE_FAN_URL ?? 'http://localhost:5174';
