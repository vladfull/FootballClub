import { useMemo, useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import type { Match, MatchStatus, MatchVenue, Paged } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ErrorBox, Field, Status, useFormat } from '../../components/common';

const WRITE = ['Admin', 'Coach', 'TicketManager'];
const LIFECYCLE = ['Admin', 'TicketManager'];
const RESULT = ['Admin', 'Coach'];
const SQUAD = ['Admin', 'Coach', 'Medical', 'SportsScience', 'SportingDirector'];

/** Бейдж статусу матчу. */
function MatchBadge({ status }: { status: MatchStatus }) {
  const { t } = useTranslation();
  const tone = status === 'Played' ? 'ok' : status === 'Scheduled' ? 'neutral' : status === 'Cancelled' ? 'bad' : 'warn';
  return <Badge tone={tone}>{t(`match.status.${status}`)}</Badge>;
}

/** Ключ дня `YYYY-MM-DD` за локальним часом. */
export function dayKey(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** Клітинки календарного місяця (понеділок — перший день тижня); `null` — порожня клітинка. */
export function monthCells(year: number, month: number): (Date | null)[] {
  const first = new Date(year, month, 1);
  const lead = (first.getDay() + 6) % 7;
  const days = new Date(year, month + 1, 0).getDate();
  const cells: (Date | null)[] = Array.from({ length: lead }, () => null);
  for (let d = 1; d <= days; d++) cells.push(new Date(year, month, d));
  while (cells.length % 7 !== 0) cells.push(null);
  return cells;
}

/** Матчі: список і календар місяця; дії залежать від ролі. */
export function MatchesPage() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const [view, setView] = useState<'list' | 'calendar'>('list');
  const [status, setStatus] = useState('');
  const [cursor, setCursor] = useState(() => { const n = new Date(); return new Date(n.getFullYear(), n.getMonth(), 1); });
  const [creating, setCreating] = useState(false);
  const list = useQuery({
    queryKey: ['matches', status],
    queryFn: () => api<Paged<Match>>(`/api/v1/matches${qs({ status, pageSize: 200 })}`),
  });
  const canWrite = roles.some((r) => WRITE.includes(r));

  return (
    <section>
      <div className="page-head">
        <h1>{t('nav.matches')}</h1>
        {canWrite && <button className="btn btn-primary" onClick={() => setCreating((v) => !v)}>{t('match.add')}</button>}
      </div>
      {creating && <MatchForm onDone={() => setCreating(false)} />}
      <div className="filters">
        <div role="tablist" className="tabs">
          {(['list', 'calendar'] as const).map((v) => (
            <button key={v} role="tab" aria-selected={view === v} className={view === v ? 'tab active' : 'tab'} onClick={() => setView(v)}>{t(`match.view.${v}`)}</button>
          ))}
        </div>
        <Field label={t('player.statusLabel')}>
          <select value={status} onChange={(e) => setStatus(e.target.value)}>
            <option value="">{t('common.all')}</option>
            {(['Scheduled', 'Suspended', 'Postponed', 'Played', 'Cancelled'] as MatchStatus[]).map((s) => <option key={s} value={s}>{t(`match.status.${s}`)}</option>)}
          </select>
        </Field>
      </div>
      <ErrorBox error={list.error} />
      <Status loading={list.isLoading} empty={list.data?.items.length === 0} hint={t('match.emptyHint')} />
      {list.data && list.data.items.length > 0 && (view === 'list'
        ? <MatchList items={list.data.items} />
        : <Calendar items={list.data.items} cursor={cursor} onCursor={setCursor} />)}
    </section>
  );
}

function MatchList({ items }: { items: Match[] }) {
  const { t } = useTranslation();
  const fmt = useFormat();
  const sorted = useMemo(() => [...items].sort((a, b) => a.kickoffAt.localeCompare(b.kickoffAt)), [items]);
  return (
    <table className="table">
      <thead>
        <tr><th>{t('match.kickoff')}</th><th>{t('match.opponent')}</th><th>{t('match.competition')}</th><th>{t('match.venueLabel')}</th><th>{t('player.statusLabel')}</th><th>{t('match.result')}</th><th /></tr>
      </thead>
      <tbody>
        {sorted.map((m) => (
          <tr key={m.id}>
            <td data-label={t('match.kickoff')}>{fmt.dateTime(m.kickoffAt)}{m.postponedTo && <small className="muted"> → {fmt.dateTime(m.postponedTo)}</small>}</td>
            <td data-label={t('match.opponent')}>{m.opponent}</td>
            <td data-label={t('match.competition')}>{m.competition}</td>
            <td data-label={t('match.venueLabel')}>{t(`match.venue.${m.venue}`)}</td>
            <td data-label={t('player.statusLabel')}><MatchBadge status={m.status} /></td>
            <td data-label={t('match.result')}>{m.result ?? '—'}</td>
            <td><MatchActions match={m} /></td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Місячний календар: у клітинці — суперники матчів дня; на 360 px клітинки компактні. */
function Calendar({ items, cursor, onCursor }: { items: Match[]; cursor: Date; onCursor: (d: Date) => void }) {
  const { i18n, t } = useTranslation();
  const byDay = useMemo(() => {
    const m = new Map<string, Match[]>();
    for (const x of items) { const k = dayKey(new Date(x.kickoffAt)); m.set(k, [...(m.get(k) ?? []), x]); }
    return m;
  }, [items]);
  const cells = monthCells(cursor.getFullYear(), cursor.getMonth());
  const title = cursor.toLocaleDateString(i18n.language === 'en' ? 'en-GB' : 'uk-UA', { month: 'long', year: 'numeric' });
  const weekdays = t('match.weekdays', { returnObjects: true }) as string[];
  return (
    <div>
      <div className="pager">
        <button onClick={() => onCursor(new Date(cursor.getFullYear(), cursor.getMonth() - 1, 1))}>{t('common.prev')}</button>
        <strong>{title}</strong>
        <button onClick={() => onCursor(new Date(cursor.getFullYear(), cursor.getMonth() + 1, 1))}>{t('common.next')}</button>
      </div>
      <div className="calendar" role="grid">
        {weekdays.map((w) => <div key={w} className="cal-head" role="columnheader">{w}</div>)}
        {cells.map((d, i) => (
          <div key={i} className={d ? 'cal-cell' : 'cal-cell cal-empty'} role="gridcell">
            {d && <span className="cal-day">{d.getDate()}</span>}
            {d && byDay.get(dayKey(d))?.map((m) => (
              <span key={m.id} className={`cal-match cal-${m.status}`} title={`${m.opponent} — ${t(`match.status.${m.status}`)}`}>{m.opponent}</span>
            ))}
          </div>
        ))}
      </div>
    </div>
  );
}

type ActionKey = 'postpone' | 'suspend' | 'resume' | 'cancel' | 'result';

/** Дії над матчем згідно зі станом і роллю; дії, що потребують причини або результату, відкривають компактну форму. */
function MatchActions({ match }: { match: Match }) {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const qc = useQueryClient();
  const [open, setOpen] = useState<ActionKey | null>(null);
  const [reason, setReason] = useState('');
  const [date, setDate] = useState('');
  const [result, setResult] = useState('');
  const run = useMutation({
    mutationFn: (a: ActionKey) => {
      const body = a === 'postpone' ? { newKickoffAt: date ? new Date(date).toISOString() : null, reason }
        : a === 'result' ? { result } : { reason };
      return api(`/api/v1/matches/${match.id}/${a}`, { method: 'POST', body });
    },
    onSuccess: () => { setOpen(null); setReason(''); setResult(''); void qc.invalidateQueries({ queryKey: ['matches'] }); },
  });
  const life = roles.some((r) => LIFECYCLE.includes(r));
  const res = roles.some((r) => RESULT.includes(r));
  const squad = roles.some((r) => SQUAD.includes(r)) && (match.status === 'Scheduled' || match.status === 'Suspended');
  const s = match.status;
  const actions: ActionKey[] = [];
  if (life && (s === 'Scheduled' || s === 'Suspended')) actions.push('postpone');
  if (life && s === 'Scheduled') actions.push('suspend', 'cancel');
  if (life && s === 'Suspended') actions.push('resume');
  if (res && (s === 'Scheduled' || s === 'Suspended')) actions.push('result');
  if (actions.length === 0 && !squad) return null;
  const submit = (e: FormEvent) => { e.preventDefault(); if (open) run.mutate(open); };
  return (
    <div className="match-actions">
      <div className="actions">
        {squad && <Link className="btn btn-small" to={`/matches/${match.id}/squad`}>{t('squad.open')}</Link>}
        {actions.map((a) => <button key={a} className="btn btn-small" aria-expanded={open === a} onClick={() => setOpen(open === a ? null : a)}>{t(`match.actions.${a}`)}</button>)}
      </div>
      {open && (
        <form className="inline-form" onSubmit={submit}>
          {open === 'result'
            ? <input required placeholder="2:1" pattern="\d+:\d+" value={result} onChange={(e) => setResult(e.target.value)} aria-label={t('match.result')} />
            : <>
                {open === 'postpone' && <input type="datetime-local" value={date} onChange={(e) => setDate(e.target.value)} aria-label={t('match.newKickoff')} />}
                <input required placeholder={t('audit.reason')} value={reason} onChange={(e) => setReason(e.target.value)} aria-label={t('audit.reason')} />
              </>}
          <button className="btn btn-primary btn-small" type="submit" disabled={run.isPending}>{t('common.confirm')}</button>
        </form>
      )}
      <ErrorBox error={run.error} />
    </div>
  );
}

function MatchForm({ onDone }: { onDone: () => void }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const [f, setF] = useState({ competition: '', opponent: '', kickoffAt: '', venue: 'Home' as MatchVenue });
  const create = useMutation({
    mutationFn: () => api('/api/v1/matches', { method: 'POST', body: { ...f, kickoffAt: new Date(f.kickoffAt).toISOString() } }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['matches'] }); onDone(); },
  });
  return (
    <form className="form card" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
      <Field label={t('match.competition')}><input required value={f.competition} onChange={(e) => setF({ ...f, competition: e.target.value })} /></Field>
      <Field label={t('match.opponent')}><input required value={f.opponent} onChange={(e) => setF({ ...f, opponent: e.target.value })} /></Field>
      <Field label={t('match.kickoff')}><input required type="datetime-local" value={f.kickoffAt} onChange={(e) => setF({ ...f, kickoffAt: e.target.value })} /></Field>
      <Field label={t('match.venueLabel')}>
        <select value={f.venue} onChange={(e) => setF({ ...f, venue: e.target.value as MatchVenue })}>
          {(['Home', 'Away', 'Neutral'] as MatchVenue[]).map((v) => <option key={v} value={v}>{t(`match.venue.${v}`)}</option>)}
        </select>
      </Field>
      <div className="actions"><button className="btn btn-primary" type="submit" disabled={create.isPending}>{t('common.save')}</button></div>
      <ErrorBox error={create.error} />
    </form>
  );
}
