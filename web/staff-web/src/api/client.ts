import { apiBase, userManager } from '../auth/config';

/** Помилка API у форматі `application/problem+json`: стабільний `code` + довільні додаткові поля. */
export class ApiError extends Error {
  constructor(
    public status: number,
    public code: string | undefined,
    public title: string,
    public extensions: Record<string, unknown> = {},
  ) {
    super(title);
  }
}

/** Параметри запиту до API. */
export interface ApiInit {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  body?: unknown;
  /** Причина зміни для журналу (заголовок `X-Change-Reason`). */
  reason?: string;
}

/** Будує рядок запиту, пропускаючи порожні значення. */
export function qs(params: Record<string, string | number | boolean | undefined | null>): string {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : '';
}

/** Виконує запит до Gateway з bearer-токеном поточного користувача. Помилки перетворюються на {@link ApiError}. */
export async function api<T>(path: string, init: ApiInit = {}): Promise<T> {
  const user = await userManager.getUser();
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (user) headers.Authorization = `Bearer ${user.access_token}`;
  if (init.body !== undefined) headers['Content-Type'] = 'application/json';
  if (init.reason) headers['X-Change-Reason'] = init.reason;
  const res = await fetch(`${apiBase}${path}`, {
    method: init.method ?? 'GET',
    headers,
    body: init.body === undefined ? undefined : JSON.stringify(init.body),
  });
  if (res.status === 204) return undefined as T;
  const text = await res.text();
  const data = text ? (JSON.parse(text) as Record<string, unknown>) : {};
  if (!res.ok) {
    const { code, title, ...rest } = data as { code?: string; title?: string };
    throw new ApiError(res.status, code, title ?? res.statusText, rest);
  }
  return data as T;
}

/** Завантажує файл як `multipart/form-data` (поле `file`) разом із додатковими полями. */
export async function upload<T>(path: string, file: File, fields: Record<string, string> = {}): Promise<T> {
  const user = await userManager.getUser();
  const form = new FormData();
  form.append('file', file);
  for (const [k, v] of Object.entries(fields)) form.append(k, v);
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (user) headers.Authorization = `Bearer ${user.access_token}`;
  const res = await fetch(`${apiBase}${path}`, { method: 'POST', headers, body: form });
  const text = await res.text();
  const data = text ? (JSON.parse(text) as Record<string, unknown>) : {};
  if (!res.ok) {
    const { code, title, ...rest } = data as { code?: string; title?: string };
    throw new ApiError(res.status, code, title ?? res.statusText, rest);
  }
  return data as T;
}

/** Завантажує файл (наприклад CSV) і повертає blob з іменем із `Content-Disposition`. */
export async function download(path: string, method: 'GET' | 'POST' = 'POST'): Promise<{ blob: Blob; name: string }> {
  const user = await userManager.getUser();
  const headers: Record<string, string> = {};
  if (user) headers.Authorization = `Bearer ${user.access_token}`;
  const res = await fetch(`${apiBase}${path}`, { method, headers });
  if (!res.ok) {
    let data: { code?: string; title?: string } = {};
    try { data = await res.json(); } catch { /* тіло не JSON */ }
    const { code, title, ...rest } = data;
    throw new ApiError(res.status, code, title ?? res.statusText, rest);
  }
  const m = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(res.headers.get('content-disposition') ?? '');
  return { blob: await res.blob(), name: m ? decodeURIComponent(m[1]) : 'export.csv' };
}

/** Зберігає blob як файл через тимчасове посилання. */
export function saveBlob(blob: Blob, name: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url; a.download = name; document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
