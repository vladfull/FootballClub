import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, type Profile as ProfileDto } from '../api';
import { setLanguage } from '../i18n';

/** Профіль: мова інтерфейсу й листів, телефон. */
export function Profile() {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const [phone, setPhone] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const q = useQuery({ queryKey: ['profile'], queryFn: () => api<ProfileDto>('/me/profile') });
  if (q.isLoading || !q.data) return <p role="status">{t('common.loading')}</p>;
  async function save(language: 'uk' | 'en', ph?: string) {
    await api('/me/profile', { method: 'PATCH', body: { language, phone: ph } });
    await setLanguage(language);
    await qc.invalidateQueries({ queryKey: ['profile'] });
    setSaved(true);
  }
  const p = q.data;
  return (
    <section>
      <h1>{t('profile.title')}</h1>
      <p>{p.email}</p>
      <label>{t('profile.language')}{' '}
        <select value={p.language} onChange={(e) => void save(e.target.value as 'uk' | 'en')}>
          <option value="uk">Українська</option>
          <option value="en">English</option>
        </select>
      </label>
      <p><label>{t('profile.phone')} <input value={phone ?? p.phone ?? ''} onChange={(e) => setPhone(e.target.value)} /></label>{' '}
        <button onClick={() => void save(p.language as 'uk' | 'en', phone ?? '')}>{t('common.save')}</button></p>
      <p>
        <label>
          <input type="checkbox" data-testid="marketing-consent" checked={!!p.marketingConsent}
            onChange={(e) => void api('/me/profile', { method: 'PATCH', body: { marketingConsent: e.target.checked } }).then(() => qc.invalidateQueries({ queryKey: ['profile'] })).then(() => setSaved(true))} />
          {' '}{t('profile.marketing')}
        </label>
        {p.consentChangedAt && <small className="muted"> ({t('profile.consentChanged', { date: new Date(p.consentChangedAt).toLocaleDateString() })})</small>}
      </p>
      {saved && <p role="status">{t('profile.saved')}</p>}
    </section>
  );
}
