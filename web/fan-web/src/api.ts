import { apiBase, userManager } from './auth/config';

/** Помилка API у форматі `application/problem+json` зі стабільним `code`. */
export class ApiError extends Error {
  constructor(public status: number, public code: string | undefined, public title: string, public ext: Record<string, unknown> = {}) {
    super(title);
  }
}

/** Параметри запиту. */
export interface ApiInit {
  method?: 'GET' | 'POST' | 'PATCH' | 'DELETE';
  body?: unknown;
  headers?: Record<string, string>;
}

const ticketing = `${apiBase}/api/v1/ticketing`;

/** Виконує запит до Ticketing через Gateway; токен додається, якщо користувач увійшов (перегляд матчів анонімний). */
export async function api<T>(path: string, init: ApiInit = {}): Promise<T> {
  const headers: Record<string, string> = { ...init.headers };
  const user = await userManager.getUser();
  if (user && !user.expired) headers.Authorization = `Bearer ${user.access_token}`;
  if (init.body !== undefined) headers['Content-Type'] = 'application/json';
  const res = await fetch(`${ticketing}${path}`, { method: init.method ?? 'GET', headers, body: init.body === undefined ? undefined : JSON.stringify(init.body) });
  if (!res.ok) {
    let p: { title?: string; code?: string } & Record<string, unknown> = {};
    try { p = await res.json(); } catch { /* тіло не JSON */ }
    const { title, code, ...rest } = p;
    throw new ApiError(res.status, code, title ?? res.statusText, rest);
  }
  if (res.status === 204) return undefined as T;
  const ct = res.headers.get('content-type') ?? '';
  return (ct.includes('json') ? await res.json() : await res.text()) as T;
}

/** Завантажує QR-зображення (SVG) квитка як blob-URL. */
export async function fetchQr(ticketId: string): Promise<string> {
  const svg = await api<string>(`/me/tickets/${ticketId}/qr`);
  return URL.createObjectURL(new Blob([svg], { type: 'image/svg+xml' }));
}

/** Подія продажу (публічне представлення). */
export interface SaleEvent {
  id: string; matchId: string; competition: string; opponent: string; kickoffAt: string;
  status: 'Draft' | 'Open' | 'Paused' | 'Closed' | 'Postponed' | 'Cancelled';
  opensAt?: string; closesAt?: string; saleLimit: number; postponedTo?: string; minPrice?: number;
}
/** Сектор на схемі. */
export interface SeatMapSector { sectorId: string; code: string; name: string; isAwayFans: boolean; isOpen: boolean; capacity: number; available: number; category?: string; price?: number }
/** Місце на схемі сектора. */
export interface SeatMapSeat { seatId: string; row: number; number: number; isAccessible: boolean; status: 'Available' | 'Held' | 'Sold' }
/** Утримання місць. */
export interface Hold { holdId: string; saleEventId: string; expiresAt: string; seats: { seatId: string; sectorCode: string; row: number; number: number; price: number }[]; total: number }
/** Квиток. */
export interface Ticket {
  id: string; saleEventId: string; competition: string; opponent: string; kickoffAt: string; sectorCode: string; row: number; number: number; price: number;
  status: string; saleEventStatus: string; postponedTo?: string; decisionDeadline?: string;
}
/** Замовлення. */
export interface MyOrder { id: string; saleEventId?: string; opponent?: string; kickoffAt?: string; status: string; total: number; createdAt: string; expiresAt: string; paymentUrl?: string; seats: number }
/** Продукт абонемента. */
export interface SeasonProduct { id: string; season: string; kind: string; name: string; price: number; validFrom: string; validTo: string; isActive: boolean }
/** Абонемент вболівальника. */
export interface SeasonTicket { id: string; productId: string; season: string; kind: string; status: string; sectorCode: string; row: number; number: number; validFrom: string; validTo: string }
/** Профіль. */
export interface Profile { id: string; email?: string; displayName?: string; language: string; phone?: string; marketingConsent?: boolean; consentChangedAt?: string }
