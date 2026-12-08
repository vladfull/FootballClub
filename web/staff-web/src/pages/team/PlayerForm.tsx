import { useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useMutation } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import { useTeams } from '../../api/hooks';
import type { Player } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { ErrorBox, Field } from '../../components/common';

const POSITIONS = ['GK', 'RB', 'CB', 'LB', 'DM', 'CM', 'AM', 'RW', 'LW', 'ST'];

/** Чи особа неповнолітня (до 18 років) на сьогодні. */
export function isMinor(birth: string, now = new Date()): boolean {
  if (!birth) return false;
  const d = new Date(birth);
  const adult = new Date(d.getFullYear() + 18, d.getMonth(), d.getDate());
  return adult > now;
}

/** Форма «Додати гравця»: дублікат гравця блокує створення, дублікат кандидата пропонує створити гравця з кандидата. */
export function PlayerForm() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const { roles } = useAuth();
  const teams = useTeams();
  const [f, setF] = useState({
    firstName: '', lastName: '', firstNameEn: '', lastNameEn: '', birthDate: '', nationalities: 'UA', passportNo: '',
    position: '', preferredFoot: '', heightCm: '', weightKg: '', shirtNumber: '', teamId: '', guardianContact: '',
  });
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF((s) => ({ ...s, [k]: e.target.value }));
  const num = (v: string) => (v === '' ? null : Number(v));
  const body = () => ({
    firstName: f.firstName, lastName: f.lastName, firstNameEn: f.firstNameEn, lastNameEn: f.lastNameEn, birthDate: f.birthDate,
    nationalities: f.nationalities.split(',').map((x) => x.trim()).filter(Boolean), passportNo: f.passportNo || null,
    positions: f.position ? [f.position] : [], preferredFoot: f.preferredFoot || null, heightCm: num(f.heightCm), weightKg: num(f.weightKg),
    shirtNumber: num(f.shirtNumber), teamId: f.teamId, guardianContact: f.guardianContact || null,
  });
  const create = useMutation({
    mutationFn: () => api<Player>('/api/v1/players', { method: 'POST', body: body() }),
    onSuccess: (p) => nav(`/team/${p.id}`),
  });
  const candidateId = create.error instanceof ApiError && create.error.code === 'team.player.duplicate_candidate'
    ? String(create.error.extensions.candidateId) : null;
  const existingId = create.error instanceof ApiError && create.error.code === 'team.player.duplicate'
    ? String(create.error.extensions.existingPlayerId) : null;
  const fromCandidate = useMutation({
    mutationFn: () => api<Player>(`/api/v1/players/from-candidate/${candidateId}`, {
      method: 'POST',
      body: {
        teamId: f.teamId, firstNameEn: f.firstNameEn, lastNameEn: f.lastNameEn, passportNo: f.passportNo || null,
        preferredFoot: f.preferredFoot || null, heightCm: num(f.heightCm), weightKg: num(f.weightKg), shirtNumber: num(f.shirtNumber),
        guardianContact: f.guardianContact || null,
      },
    }),
    onSuccess: (p) => nav(`/team/${p.id}`),
  });
  const submit = (e: FormEvent) => { e.preventDefault(); create.mutate(); };
  const canConvert = roles.some((r) => ['Legal', 'SportingDirector'].includes(r));

  return (
    <section>
      <p><Link to="/team">← {t('nav.team')}</Link></p>
      <h1>{t('player.add')}</h1>
      <form className="form" onSubmit={submit}>
        <Field label={t('player.firstName')}><input required value={f.firstName} onChange={set('firstName')} /></Field>
        <Field label={t('player.lastName')}><input required value={f.lastName} onChange={set('lastName')} /></Field>
        <Field label={t('player.firstNameEn')}><input required value={f.firstNameEn} onChange={set('firstNameEn')} /></Field>
        <Field label={t('player.lastNameEn')}><input required value={f.lastNameEn} onChange={set('lastNameEn')} /></Field>
        <Field label={t('player.birthDate')}><input required type="date" value={f.birthDate} onChange={set('birthDate')} /></Field>
        <Field label={t('player.nationalities')} hint={t('player.nationalitiesHint')}><input required value={f.nationalities} onChange={set('nationalities')} /></Field>
        <Field label={t('player.team')}>
          <select required value={f.teamId} onChange={set('teamId')}>
            <option value="">—</option>
            {teams.data?.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
          </select>
        </Field>
        <Field label={t('player.positions')}>
          <select value={f.position} onChange={set('position')}>
            <option value="">—</option>
            {POSITIONS.map((p) => <option key={p} value={p}>{p}</option>)}
          </select>
        </Field>
        <Field label={t('player.preferredFoot')}>
          <select value={f.preferredFoot} onChange={set('preferredFoot')}>
            <option value="">—</option>
            {['Left', 'Right', 'Both'].map((p) => <option key={p} value={p}>{t(`player.foot.${p}`)}</option>)}
          </select>
        </Field>
        <Field label={t('player.height')}><input type="number" min={100} max={230} value={f.heightCm} onChange={set('heightCm')} /></Field>
        <Field label={t('player.weight')}><input type="number" min={30} max={150} value={f.weightKg} onChange={set('weightKg')} /></Field>
        <Field label={t('player.shirtNumber')}><input type="number" min={1} max={99} value={f.shirtNumber} onChange={set('shirtNumber')} /></Field>
        <Field label={t('player.passport')}><input value={f.passportNo} onChange={set('passportNo')} /></Field>
        {isMinor(f.birthDate) && (
          <Field label={t('player.guardian')} hint={t('player.guardianHint')}>
            <input required value={f.guardianContact} onChange={set('guardianContact')} />
          </Field>
        )}
        <div className="actions"><button className="btn btn-primary" type="submit" disabled={create.isPending}>{t('common.save')}</button></div>
      </form>

      {existingId && (
        <div role="alert" className="alert alert-warn">
          {t('errors.team.player.duplicate')} <Link to={`/team/${existingId}`}>{t('player.openExisting')}</Link>
        </div>
      )}
      {candidateId && (
        <div role="alert" className="alert alert-warn">
          <p>{t('player.candidateFound')}</p>
          {canConvert
            ? <button className="btn btn-primary" onClick={() => fromCandidate.mutate()} disabled={fromCandidate.isPending}>{t('player.createFromCandidate')}</button>
            : <p className="muted">{t('player.candidateNoRights')}</p>}
        </div>
      )}
      {!existingId && !candidateId && <ErrorBox error={create.error} />}
      <ErrorBox error={fromCandidate.error} />
    </section>
  );
}
