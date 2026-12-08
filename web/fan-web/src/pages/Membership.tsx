import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../api';

/** Стан членства вболівальника (відповідь `/me/membership`). */
export interface MembershipState {
  isMember: boolean; tier: string | null; balance: number; lifetimeEarned: number; nextTier: string | null;
  pointsToNext: number | null; joinedAt: string | null; priorityHours: number;
}
/** Запис історії балів. */
export interface LoyaltyEntry { id: number; kind: string; points: number; note: string | null; createdAt: string }

/** Членство і бали: рівень, баланс, прогрес до наступного рівня, історія, пріоритет у черзі; вступ і вихід. */
export function Membership() {
  const { t, i18n } = useTranslation();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['loyalty'], queryFn: () => api<{ state: MembershipState; items: LoyaltyEntry[] }>('/me/loyalty') });
  const refresh = () => qc.invalidateQueries({ queryKey: ['loyalty'] });
  const join = useMutation({ mutationFn: () => api('/me/membership', { method: 'POST' }), onSuccess: refresh });
  const leave = useMutation({ mutationFn: () => api('/me/membership', { method: 'DELETE' }), onSuccess: refresh });
  if (q.isLoading || !q.data) return <p role="status">{t('common.loading')}</p>;
  const { state: s, items } = q.data;
  const loc = i18n.language === 'en' ? 'en-GB' : 'uk-UA';
  const total = s.pointsToNext !== null ? s.lifetimeEarned + s.pointsToNext : s.lifetimeEarned;
  const pct = total > 0 ? Math.min(100, Math.round((100 * s.lifetimeEarned) / total)) : 100;
  return (
    <section>
      <h1>{t('membership.title')}</h1>
      {!s.isMember ? (
        <div className="card">
          <p>{t('membership.intro', { hours: s.priorityHours })}</p>
          <button onClick={() => join.mutate()} disabled={join.isPending}>{t('membership.join')}</button>
        </div>
      ) : (
        <>
          <div className="card" data-testid="membership-card">
            <p><strong>{t('membership.tier')}:</strong> <span data-testid="tier">{t(`membership.tiers.${s.tier ?? 'Member'}`)}</span></p>
            <p><strong>{t('membership.balance')}:</strong> <span data-testid="balance">{s.balance}</span></p>
            <p className="muted">{t('membership.earned', { n: s.lifetimeEarned })}</p>
            {s.nextTier && s.pointsToNext !== null && (
              <>
                <progress max={100} value={pct} aria-label={t('membership.progress')} style={{ width: '100%' }} />
                <p>{t('membership.toNext', { n: s.pointsToNext, tier: t(`membership.tiers.${s.nextTier}`) })}</p>
              </>
            )}
            <p>{t('membership.priority', { hours: s.priorityHours })}</p>
            <button onClick={() => { if (window.confirm(t('membership.leaveConfirm'))) leave.mutate(); }} disabled={leave.isPending}>{t('membership.leave')}</button>
          </div>
          <h2>{t('membership.history')}</h2>
          {items.length === 0 ? <p>{t('membership.empty')}</p> : (
            <ul data-testid="history">
              {items.map((x) => (
                <li key={x.id}>{new Date(x.createdAt).toLocaleDateString(loc)} · {t(`membership.kinds.${x.kind}`, { defaultValue: x.kind })} · <strong>{x.points > 0 ? `+${x.points}` : x.points}</strong>{x.note ? ` · ${x.note}` : ''}</li>
              ))}
            </ul>
          )}
        </>
      )}
      {(join.error || leave.error) && <p className="err" role="alert">{t('common.error')}</p>}
    </section>
  );
}
