import type { ReportInput } from '../api/types';

/** Стан елемента офлайн-черги скаутських звітів. */
export type QueueStatus = 'pending' | 'synced' | 'failed';

/** Елемент черги: звіт, що ще не підтверджено сервером. */
export interface QueueItem {
  /** Збігається з `clientGeneratedId` звіту — це ключ ідемпотентності на сервері. */
  id: string;
  body: ReportInput;
  status: QueueStatus;
  createdAt: string;
  /** Код помилки сервера для `failed`. */
  error?: string;
  /** Підпис кандидата для відображення без запиту до API. */
  candidateName?: string;
}

/** Сховище черги (IndexedDB у браузері; у тестах — пам'ять). */
export interface QueueStore {
  put(item: QueueItem): Promise<void>;
  all(): Promise<QueueItem[]>;
  remove(id: string): Promise<void>;
  getCache<T>(key: string): Promise<T | undefined>;
  setCache(key: string, value: unknown): Promise<void>;
}

/** Пам'ятне сховище для тестів. */
export class MemoryQueueStore implements QueueStore {
  items = new Map<string, QueueItem>();
  cache = new Map<string, unknown>();
  async put(item: QueueItem) { this.items.set(item.id, { ...item }); }
  async all() { return [...this.items.values()].sort((a, b) => a.createdAt.localeCompare(b.createdAt)); }
  async remove(id: string) { this.items.delete(id); }
  async getCache<T>(key: string) { return this.cache.get(key) as T | undefined; }
  async setCache(key: string, value: unknown) { this.cache.set(key, value); }
}

const DB = 'fc-staff-offline';

function open(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const r = indexedDB.open(DB, 1);
    r.onupgradeneeded = () => {
      r.result.createObjectStore('queue', { keyPath: 'id' });
      r.result.createObjectStore('cache');
    };
    r.onsuccess = () => resolve(r.result);
    r.onerror = () => reject(r.error);
  });
}

function run<T>(store: string, mode: IDBTransactionMode, fn: (s: IDBObjectStore) => IDBRequest<T>): Promise<T> {
  return open().then((db) => new Promise<T>((resolve, reject) => {
    const req = fn(db.transaction(store, mode).objectStore(store));
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error);
  }));
}

/** Сховище в IndexedDB браузера. */
export const idbStore: QueueStore = {
  put: async (item) => { await run('queue', 'readwrite', (s) => s.put(item)); },
  all: async () => (await run<QueueItem[]>('queue', 'readonly', (s) => s.getAll())).sort((a, b) => a.createdAt.localeCompare(b.createdAt)),
  remove: async (id) => { await run('queue', 'readwrite', (s) => s.delete(id)); },
  getCache: async <T,>(key: string) => run<T | undefined>('cache', 'readonly', (s) => s.get(key)),
  setCache: async (key, value) => { await run('cache', 'readwrite', (s) => s.put(value, key)); },
};

/** Додає звіт до черги. */
export async function enqueueReport(store: QueueStore, body: ReportInput, candidateName?: string): Promise<QueueItem> {
  const item: QueueItem = { id: body.clientGeneratedId, body: { ...body, createdOffline: true }, status: 'pending', createdAt: new Date().toISOString(), candidateName };
  await store.put(item);
  return item;
}

/** Результат спроби відправки одного звіту. */
export type SendOutcome = { kind: 'ok' } | { kind: 'rejected'; code: string } | { kind: 'retry' };

/** Підсумок синхронізації. */
export interface SyncResult { synced: number; failed: number; remaining: number }

/**
 * Відправляє всі `pending`-елементи по черзі. Сервер ідемпотентний за `clientGeneratedId` (повтор → 200 з наявним звітом),
 * тому повторна відправка після обриву зв'язку не створює дублів. `rejected` (4xx) позначається `failed` без повторів;
 * `retry` (мережа, 401, 5xx) залишає елемент у черзі та зупиняє цикл.
 */
export async function syncQueue(store: QueueStore, send: (body: ReportInput) => Promise<SendOutcome>): Promise<SyncResult> {
  let synced = 0, failed = 0;
  for (const item of await store.all()) {
    if (item.status !== 'pending') continue;
    const out = await send(item.body);
    if (out.kind === 'retry') break;
    if (out.kind === 'ok') { await store.put({ ...item, status: 'synced', error: undefined }); synced++; }
    else { await store.put({ ...item, status: 'failed', error: out.code }); failed++; }
  }
  const remaining = (await store.all()).filter((i) => i.status === 'pending').length;
  return { synced, failed, remaining };
}

/** Чи помилка означає відсутність зв'язку або тимчасовий збій (повтор доречний). */
export function isRetryable(e: unknown): boolean {
  if (e instanceof TypeError) return true;
  const status = (e as { status?: number } | null)?.status;
  return status === 401 || status === 408 || status === 429 || (status !== undefined && status >= 500);
}
