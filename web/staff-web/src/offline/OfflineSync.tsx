import { useCallback, useEffect, useRef, useState, useSyncExternalStore } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../api/client';
import type { ReportInput, ScoutReport } from '../api/types';
import { idbStore, isRetryable, syncQueue, type QueueItem, type SendOutcome } from './queue';

const subs = new Set<() => void>();
const subscribe = (cb: () => void) => { subs.add(cb); return () => { subs.delete(cb); }; };
let version = 0;
/** Повідомляє підписників, що черга змінилась. */
export function queueChanged() { version++; subs.forEach((s) => s()); }

/** Чи є мережа за даними браузера. */
export function useOnline(): boolean {
  return useSyncExternalStore(
    (cb) => { window.addEventListener('online', cb); window.addEventListener('offline', cb); return () => { window.removeEventListener('online', cb); window.removeEventListener('offline', cb); }; },
    () => navigator.onLine,
  );
}

/** Поточна черга офлайн-звітів (оновлюється при змінах). */
export function useQueue(): QueueItem[] {
  const v = useSyncExternalStore(subscribe, () => version);
  const [items, setItems] = useState<QueueItem[]>([]);
  useEffect(() => { void idbStore.all().then(setItems).catch(() => setItems([])); }, [v]);
  return items;
}

/** Відправляє звіт на сервер і класифікує результат для {@link syncQueue}. */
export async function sendReport(body: ReportInput): Promise<SendOutcome> {
  try {
    await api<ScoutReport>('/api/v1/scout-reports', { method: 'POST', body });
    return { kind: 'ok' };
  } catch (e) {
    if (isRetryable(e)) return { kind: 'retry' };
    return { kind: 'rejected', code: e instanceof ApiError ? (e.code ?? String(e.status)) : 'unknown' };
  }
}

let syncing = false;
/** Запускає синхронізацію черги (один виклик одночасно; сервер ідемпотентний, тож повтор безпечний). */
export async function syncNow(): Promise<void> {
  if (syncing || !navigator.onLine) return;
  syncing = true;
  try { await syncQueue(idbStore, sendReport); } finally { syncing = false; queueChanged(); }
}

/** Фоновий синхронізатор і смуга стану мережі: синхронізує при появі зв'язку, при старті й раз на 30 с. */
export function OfflineSync() {
  const { t } = useTranslation();
  const online = useOnline();
  const items = useQueue();
  const qc = useQueryClient();
  const pending = items.filter((i) => i.status === 'pending').length;
  const prev = useRef(pending);
  const run = useCallback(() => { void syncNow(); }, []);
  useEffect(() => {
    run();
    window.addEventListener('online', run);
    const timer = window.setInterval(run, 30_000);
    return () => { window.removeEventListener('online', run); window.clearInterval(timer); };
  }, [run]);
  useEffect(() => {
    if (prev.current > pending) void qc.invalidateQueries({ queryKey: ['reports'] });
    prev.current = pending;
  }, [pending, qc]);
  if (online && pending === 0) return null;
  return (
    <div role="status" className={online ? 'alert alert-warn' : 'alert alert-error'} data-testid="net-banner">
      {!online && <strong>{t('common.offline')}. </strong>}
      {pending > 0 && t('offline.pending', { count: pending })}
      {!online && pending === 0 && t('offline.hint')}
    </div>
  );
}
