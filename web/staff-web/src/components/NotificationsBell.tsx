import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../api/client';
import type { Paged } from '../api/types';
import { useRealtimeStatus } from '../realtime/Realtime';
import { useFormat } from './common';

/** Сповіщення користувача (модуль Notifications). */
export interface UserNotification { id: string; titleKey: string; payload: Record<string, unknown>; createdAt: string; readAt: string | null }

/** Дзвіночок сповіщень у шапці: лічильник непрочитаних і випадний список; оновлюється подією SignalR `NotificationCreated`. */
export function NotificationsBell() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const live = useRealtimeStatus();
  const [open, setOpen] = useState(false);
  const list = useQuery({
    queryKey: ['notifications', 'bell'],
    queryFn: () => api<Paged<UserNotification>>('/api/v1/notifications?unread=true&pageSize=10'),
    retry: false,
    refetchInterval: live === 'connected' ? false : 60_000,
  });
  const read = useMutation({
    mutationFn: (id: string) => api(`/api/v1/notifications/${id}/read`, { method: 'POST' }),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['notifications'] }),
  });
  const count = list.data?.total ?? 0;
  return (
    <div className="bell">
      <button className="btn btn-small" aria-label={t('notifications.title')} aria-expanded={open} onClick={() => setOpen((v) => !v)}>
        <span aria-hidden="true">🔔</span>{count > 0 && <span className="bell-count" data-testid="bell-count">{count}</span>}
      </button>
      {open && (
        <div className="bell-panel card" role="dialog" aria-label={t('notifications.title')}>
          {list.data?.items.length === 0 && <p className="empty">{t('notifications.empty')}</p>}
          <ul className="notes">
            {list.data?.items.map((n) => (
              <li key={n.id}>
                <span>{t(n.titleKey, { ...n.payload, defaultValue: n.titleKey })} <small className="muted">{fmt.dateTime(n.createdAt)}</small></span>
                <button className="btn btn-small" onClick={() => read.mutate(n.id)}>{t('notifications.markRead')}</button>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}
