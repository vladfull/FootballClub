/** Стовпець діаграми. */
export interface Bar { label: string; value: number; color?: string }

/** Ширина стовпця в пікселях viewBox для значення `v` при максимумі `max` (горизонтальна діаграма). */
export function barWidth(v: number, max: number, w: number): number {
  return max <= 0 || v <= 0 ? 0 : Math.max(1, Math.round((v / max) * w));
}

/** Легка SVG-діаграма горизонтальними смугами без зовнішніх бібліотек (ADR-0009); підписи й значення також доступні як текст у `<title>`. */
export function BarChart({ bars, label, format = (n) => String(n) }: { bars: Bar[]; label: string; format?: (n: number) => string }) {
  const rowH = 26, labelW = 130, valueW = 70, W = 600;
  const plot = W - labelW - valueW;
  const max = Math.max(...bars.map((b) => b.value), 0);
  const H = Math.max(rowH, bars.length * rowH);
  return (
    <figure className="chart">
      <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={label} preserveAspectRatio="xMinYMin meet">
        {bars.map((b, i) => (
          <g key={`${b.label}-${i}`} transform={`translate(0 ${i * rowH})`}>
            <text x={labelW - 6} y={17} fontSize="11" textAnchor="end" fill="var(--c-text)">{b.label.length > 20 ? `${b.label.slice(0, 19)}…` : b.label}</text>
            <rect x={labelW} y={4} width={barWidth(b.value, max, plot)} height={16} rx="2" fill={b.color ?? 'var(--c-brand)'}>
              <title>{`${b.label}: ${format(b.value)}`}</title>
            </rect>
            <text x={labelW + barWidth(b.value, max, plot) + 6} y={17} fontSize="11" fill="var(--c-muted)">{format(b.value)}</text>
          </g>
        ))}
      </svg>
      <figcaption className="muted">{label}</figcaption>
    </figure>
  );
}

/** Одна смуга з сегментів (готовність складу): частки пропорційні значенням. */
export function StackedBar({ segments, label }: { segments: Bar[]; label: string }) {
  const total = segments.reduce((s, x) => s + x.value, 0);
  const W = 600, H = 28;
  let x = 0;
  return (
    <figure className="chart">
      <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={label}>
        {total === 0 ? <rect x={0} y={0} width={W} height={H} fill="var(--c-line)" rx="3" /> : segments.map((s) => {
          const w = (s.value / total) * W;
          const r = <rect key={s.label} x={x} y={0} width={w} height={H} fill={s.color ?? 'var(--c-brand)'}><title>{`${s.label}: ${s.value}`}</title></rect>;
          x += w;
          return r;
        })}
      </svg>
      <figcaption className="muted">{segments.map((s) => `${s.label}: ${s.value}`).join(' · ')}</figcaption>
    </figure>
  );
}
