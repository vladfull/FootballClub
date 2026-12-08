import { useTranslation } from 'react-i18next';
import { fanPortalUrl } from '../auth/config';

/** Пояснення для вболівальника, який увійшов у кабінет персоналу: посилання на фан-портал. */
export function FanNotice() {
  const { t } = useTranslation();
  return (
    <section role="alert">
      <h1>{t('fanNotice.title')}</h1>
      <p>{t('fanNotice.text')}</p>
      <p><a href={fanPortalUrl}>{t('fanNotice.link')}</a></p>
    </section>
  );
}
