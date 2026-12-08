import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../api/client';
import type { Paged } from '../api/types';
import { useAuth } from '../auth/AuthProvider';
import { useFormat } from '../components/common';
import { ActiveCases, TodayCheckups } from './medical/MedicalPage';

/** Сповіщення користувача (модуль Notifications). */
interface UserNotification { id: string; titleKey: string; payload: Record<string, unknown>; createdAt: string; readAt: string | null }

/** Головна сторінка: вітання та непрочитані сповіщення (віджети за роллю — наступні етапи). */
export function Home() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const { user, roles } = useAuth();
  const list = useQuery({
    queryKey: ['notifications'],
    queryFn: () => api<Paged<UserNotification>>('/api/v1/notifications?unread=true&pageSize=10'),
    retry: false,
  });
  const read = useMutation({
    mutationFn: (id: string) => api(`/api/v1/notifications/${id}/read`, { method: 'POST' }),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['notifications'] }),
  });
  return (
    <section>
      <h1>{t('home.welcome', { name: String(user?.profile?.name ?? user?.profile?.email ?? '') })}</h1>
      <p>{t('home.roles')}: {roles.map((r) => t(`roles.${r}`, { defaultValue: r })).join(', ') || t('home.noRoles')}</p>
      {roles.includes('Medical') && <><ActiveCases /><TodayCheckups /></>}
      <h2>{t('notifications.title')}</h2>
      {list.data && list.data.items.length === 0 && <p className="empty">{t('notifications.empty')}</p>}
      <ul className="notes">
        {list.data?.items.map((n) => (
          <li key={n.id}>
            <span>{t(n.titleKey, { ...n.payload, defaultValue: n.titleKey })} <small className="muted">{fmt.dateTime(n.createdAt)}</small></span>
            <button className="btn btn-small" onClick={() => read.mutate(n.id)}>{t('notifications.markRead')}</button>
          </li>
        ))}
      </ul>
    </section>
  );
}
