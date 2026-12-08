import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError } from '../api/client';

/** Повідомлення про помилку API: локалізований текст за `code`, інакше — заголовок із сервера. */
export function ErrorBox({ error }: { error: unknown }) {
  const { t, i18n } = useTranslation();
  if (!error) return null;
  let text = t('errors.unknown');
  if (error instanceof ApiError) {
    const key = error.code ? `errors.${error.code}` : '';
    text = key && i18n.exists(key) ? t(key) : error.status === 403 ? t('common.forbidden') : error.title;
  } else if (error instanceof TypeError) text = t('common.offline');
  return <p role="alert" className="alert alert-error">{text}</p>;
}

/** Стан завантаження / порожній стан з підказкою. */
export function Status({ loading, empty, hint }: { loading: boolean; empty?: boolean; hint?: string }) {
  const { t } = useTranslation();
  if (loading) return <p role="status" className="muted">{t('common.loading')}</p>;
  if (empty) return <p className="empty">{hint ?? t('common.empty')}</p>;
  return null;
}

/** Підписане поле форми. */
export function Field({ label, children, hint }: { label: string; children: ReactNode; hint?: string }) {
  return (
    <label className="field">
      <span>{label}</span>
      {children}
      {hint && <small className="muted">{hint}</small>}
    </label>
  );
}

/** Пагінація. */
export function Pager({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (p: number) => void }) {
  const { t } = useTranslation();
  const pages = Math.max(1, Math.ceil(total / pageSize));
  if (pages <= 1) return null;
  return (
    <nav className="pager" aria-label="pagination">
      <button disabled={page <= 1} onClick={() => onPage(page - 1)}>{t('common.prev')}</button>
      <span>{t('common.pageOf', { page, pages })}</span>
      <button disabled={page >= pages} onClick={() => onPage(page + 1)}>{t('common.next')}</button>
    </nav>
  );
}

/** Форматує дату й час за поточною мовою. */
export function useFormat() {
  const { i18n } = useTranslation();
  const loc = i18n.language === 'en' ? 'en-GB' : 'uk-UA';
  return {
    date: (v: string | Date) => new Date(v).toLocaleDateString(loc),
    dateTime: (v: string | Date) => new Date(v).toLocaleString(loc, { dateStyle: 'short', timeStyle: 'short' }),
  };
}

/** Кольоровий бейдж статусу. */
export function Badge({ tone, children }: { tone: 'ok' | 'warn' | 'bad' | 'neutral'; children: ReactNode }) {
  return <span className={`badge badge-${tone}`}>{children}</span>;
}

/** Бейдж статусу допуску гравця. */
export function ClearanceBadge({ status }: { status: import('../api/types').ClearanceState }) {
  const { t } = useTranslation();
  const tone = status === 'Cleared' ? 'ok' : status === 'LimitedClearance' ? 'warn' : 'bad';
  return <Badge tone={tone}>{t(`clearance.status.${status}`)}</Badge>;
}
