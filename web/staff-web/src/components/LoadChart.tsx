import { useTranslation } from 'react-i18next';
import type { DailyLoad } from '../api/types';

/** Висота стовпця в пікселях viewBox для значення `v` при максимумі `max`. */
export function barHeight(v: number, max: number, h: number): number {
  return max <= 0 ? 0 : Math.round((v / max) * h);
}

/** Легка SVG-діаграма навантаження за днями (стовпці), без зовнішніх бібліотек (ADR-0009). */
export function LoadChart({ data, label }: { data: DailyLoad[]; label: string }) {
  const { t } = useTranslation();
  const W = 600, H = 160, pad = 24;
  if (data.length === 0) return <p className="empty">{t('load.noData')}</p>;
  const max = Math.max(...data.map((d) => d.sessionLoad), 1);
  const step = (W - pad) / data.length;
  const bw = Math.max(2, step * 0.7);
  const first = data[0].date, last = data[data.length - 1].date;
  return (
    <figure className="chart">
      <svg viewBox={`0 0 ${W} ${H + 24}`} role="img" aria-label={label} preserveAspectRatio="xMidYMid meet">
        <line x1={pad} y1={H} x2={W} y2={H} stroke="var(--c-line)" />
        <text x={0} y={10} fontSize="10" fill="var(--c-muted)">{Math.round(max)}</text>
        {data.map((d, i) => {
          const h = barHeight(d.sessionLoad, max, H - 14);
          return (
            <rect key={d.date} x={pad + i * step} y={H - h} width={bw} height={h} fill="var(--c-brand)" rx="1">
              <title>{`${d.date}: ${Math.round(d.sessionLoad)}`}</title>
            </rect>
          );
        })}
        <text x={pad} y={H + 16} fontSize="10" fill="var(--c-muted)">{first}</text>
        <text x={W} y={H + 16} fontSize="10" fill="var(--c-muted)" textAnchor="end">{last}</text>
      </svg>
      <figcaption className="muted">{label}</figcaption>
    </figure>
  );
}
