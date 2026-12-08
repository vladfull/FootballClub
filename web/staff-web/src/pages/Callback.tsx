import { useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { userManager } from '../auth/config';

/** Завершення потоку authorization code + PKCE на маршруті `/callback`. */
export function Callback() {
  const nav = useNavigate();
  const { t } = useTranslation();
  const [failed, setFailed] = useState(false);
  const started = useRef(false);

  useEffect(() => {
    if (started.current) return;
    started.current = true;
    userManager.signinRedirectCallback().then(() => nav('/', { replace: true }), () => setFailed(true));
  }, [nav]);

  return <p role="status">{failed ? t('auth.error') : t('auth.signingIn')}</p>;
}
