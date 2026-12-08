import { useTranslation } from 'react-i18next';

/** Заглушка розділу, який буде реалізовано на етапах M1–M6. */
export function Stub({ name }: { name: string }) {
  const { t } = useTranslation();
  return (
    <section>
      <h1>{t(`nav.${name}`)}</h1>
      <p>{t('home.stub')}</p>
    </section>
  );
}
