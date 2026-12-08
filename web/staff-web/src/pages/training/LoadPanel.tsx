import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import type { LoadFlagKind, PlayerLoad, TeamLoad, TeamLoadFlags } from '../../api/types';
import { Badge, ClearanceBadge, ErrorBox, Status } from '../../components/common';
import { LoadChart } from '../../components/LoadChart';
import { addDays, parseYmd, ymd } from './weekUtils';

const tone = (f: LoadFlagKind) => (f === 'High' ? 'bad' : f === 'Low' ? 'warn' : 'ok');

/** Таблиця навантаження й готовності складу: допуск, 7-денне навантаження, хвилини, ACWR і позначка перевантаження. */
export function ReadinessTable({ data }: { data: TeamLoadFlags }) {
  const { t } = useTranslation();
  return (
    <table className="table" data-testid="readiness">
      <thead>
        <tr>
          <th>{t('load.player')}</th><th>{t('load.clearance')}</th><th>{t('load.acute')}</th><th>{t('load.minutes7d')}</th>
          <th>{t('load.chronic')}</th><th>ACWR</th><th>{t('load.flag')}</th>
        </tr>
      </thead>
      <tbody>
        {data.items.map((r) => (
          <tr key={r.playerId} data-testid={`row-${r.playerName}`}>
            <td data-label={t('load.player')}>{r.playerName}{r.flag === 'High' && <span title={t('load.overload')} aria-label={t('load.overload')}> ⚠</span>}</td>
            <td data-label={t('load.clearance')}><ClearanceBadge status={r.clearance} /></td>
            <td data-label={t('load.acute')}>{Math.round(r.acuteLoad)}</td>
            <td data-label={t('load.minutes7d')}>{r.minutes7d}</td>
            <td data-label={t('load.chronic')}>{Math.round(r.chronicLoad)}</td>
            <td data-label="ACWR">{r.acwr === null ? <span className="muted">{t('load.insufficient')}</span> : r.acwr.toFixed(2)}</td>
            <td data-label={t('load.flag')}><Badge tone={tone(r.flag)}>{t(`load.flag_${r.flag}`)}</Badge></td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Вкладка «Навантаження» команди: графік сумарного навантаження за 8 тижнів і таблиця готовності зі прапорцями ACWR. */
export function TeamLoadTab({ teamId }: { teamId: string }) {
  const { t } = useTranslation();
  const flags = useQuery({ queryKey: ['load', 'flags', teamId], queryFn: () => api<TeamLoadFlags>(`/api/v1/teams/${teamId}/load-flags`), enabled: !!teamId });
  const date = flags.data?.date ?? null;
  const to = date ?? ymd(new Date());
  const from = ymd(addDays(parseYmd(to), -55));
  const load = useQuery({ queryKey: ['load', 'team', teamId, from, to], queryFn: () => api<TeamLoad>(`/api/v1/teams/${teamId}/load${qs({ from, to })}`), enabled: !!teamId && !flags.isLoading });
  return (
    <div>
      <ErrorBox error={flags.error ?? load.error} />
      <Status loading={flags.isLoading} />
      {flags.data && (
        <>
          <h2>{t('load.teamChart')}</h2>
          <LoadChart data={load.data?.daily ?? []} label={t('load.chartLabel', { from, to })} />
          <h2>{t('load.readiness')}{date && <small className="muted"> — {date}</small>}</h2>
          <p className="muted">{t('load.thresholds', { high: flags.data.highThreshold, low: flags.data.lowThreshold })}</p>
          <Status loading={false} empty={flags.data.items.length === 0 || date === null} hint={t('load.empty')} />
          {date !== null && flags.data.items.length > 0 && <ReadinessTable data={flags.data} />}
        </>
      )}
    </div>
  );
}

/** Вкладка «Навантаження» гравця: денне навантаження за 8 тижнів. */
export function PlayerLoadTab({ playerId }: { playerId: string }) {
  const { t } = useTranslation();
  const to = ymd(new Date());
  const from = ymd(addDays(new Date(), -55));
  const q = useQuery({ queryKey: ['load', 'player', playerId, from, to], queryFn: () => api<PlayerLoad>(`/api/v1/players/${playerId}/load${qs({ from, to })}`) });
  return (
    <div>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} />
      {q.data && <LoadChart data={q.data.daily} label={t('load.chartLabel', { from, to })} />}
    </div>
  );
}
