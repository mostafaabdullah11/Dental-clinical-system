import { useEffect, useId, useRef, type KeyboardEvent } from 'react';
import { areaPresets, toggleTooth } from '../../lib/procedures';
import {
  chartLayout, molarGroove, sortTeeth, toothHighlight, toothName, toothPaths, type ChartTooth, type Dentition,
} from '../../lib/teeth';
import { Badge } from '../ui';
import { Icon } from '../ui/Icon';

/**
 * The Doctor's dental chart (Owner decisions 2026-11-01 and 2026-11-13): realistic crowns set in the gums of the upper and lower jaw,
 * every tooth its own click target. Teeth are numbered per quadrant — 1–8 (baby teeth A–E) from the midline outwards, so each jaw reads
 * 8 … 1 | 1 … 8 — while the selection stays in the FDI codes the API validates; a chosen tooth is always named with its quadrant
 * («علوي يمين — 1»). The chosen treatment decides the teeth (`dentition`): «أطفال» shows the baby teeth only, every other treatment the
 * permanent teeth only. The chart keeps the dental convention (the patient's right on the viewer's left) inside the RTL page. `mode`
 * follows the catalog: single = one tooth, required / optional = several; `allowArea` adds arch / quadrant / whole mouth.
 */
export function ToothChart({ dentition, mode, teeth, onTeeth, allowArea, area, onArea }: {
  dentition: Dentition;
  mode: 'single' | 'required' | 'optional';
  teeth: string[];
  onTeeth: (teeth: string[]) => void;
  allowArea: boolean;
  area: string;
  onArea: (area: string) => void;
}) {
  const single = mode === 'single';
  const primary = dentition === 'primary';

  return (
    <div className={`tooth-picker${primary ? ' pediatric' : ''}`}>
      <div className="tooth-picker-bar">
        <Badge tone="info">
          <Icon name="tooth" size={14} /> {primary ? 'الأسنان اللبنية — علاج الأطفال' : 'الأسنان الدائمة'}
        </Badge>
        <span className="hint">
          {single ? 'اختر سنًا واحدًا' : mode === 'required' ? 'اختر سنًا أو أكثر' : allowArea ? 'اختر الأسنان أو المنطقة (اختياري)' : 'اختر الأسنان (اختياري)'}
          {' — '}
          {primary ? 'كل ربع من A عند المنتصف إلى E عند الطرف' : 'كل ربع من 1 عند المنتصف إلى 8 عند الطرف'}
        </span>
      </div>

      <DentalArch dentition={dentition} selected={teeth} onToggle={(id) => onTeeth(toggleTooth(teeth, id, single))} />

      <div className="tooth-selection" aria-live="polite">
        <span className="tooth-selection-label">
          <Icon name="tooth" size={16} /> {single ? 'السن المحدد' : 'الأسنان المحددة'}
        </span>
        {teeth.length === 0 ? (
          <span className="hint">{allowArea ? 'لم يُحدَّد سن — اضغط على السن في الرسم أو اختر منطقة.' : 'اضغط على السن في الرسم لتحديده.'}</span>
        ) : (
          <ul className="tooth-chips">
            {sortTeeth(teeth).map((t) => (
              <li key={t}>
                <span>{toothName(t)}</span>
                <button type="button" className="icon-button" aria-label={`إزالة السن ${toothName(t)}`} onClick={() => onTeeth(teeth.filter((x) => x !== t))}>
                  ×
                </button>
              </li>
            ))}
          </ul>
        )}
        {teeth.length > 1 && (
          <button type="button" className="link" onClick={() => onTeeth([])}>
            مسح الكل
          </button>
        )}
      </div>

      {allowArea && (
        <div className="area-picker">
          <span className="tooth-selection-label">أو منطقة</span>
          <div className="chips area-chips" role="group" aria-label="المنطقة">
            {areaPresets.map((a) => (
              <button key={a} type="button" className={`chip${area === a ? ' selected' : ''}`} aria-pressed={area === a} onClick={() => onArea(area === a ? '' : a)}>
                {a}
              </button>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}

/** Both jaws as one SVG; every tooth is a keyboard-accessible checkbox, the gums are decoration only. */
function DentalArch({ dentition, selected, onToggle }: { dentition: Dentition; selected: string[]; onToggle: (id: string) => void }) {
  const uid = useId().replace(/:/g, '');
  const layout = chartLayout(dentition);
  const frame = useRef<HTMLDivElement>(null);

  // On a phone the chart scrolls sideways to keep teeth tappable; it opens on the midline so both sides show and both can be scrolled to.
  useEffect(() => {
    const el = frame.current;
    if (el && el.scrollWidth > el.clientWidth) {
      el.scrollLeft = (el.scrollWidth - el.clientWidth) / 2;
    }
  }, [dentition]);

  return (
    <div className="dental-chart" ref={frame}>
      <svg viewBox={`0 0 ${layout.width} ${layout.height}`} role="group"
        aria-label={dentition === 'primary' ? 'مخطط الأسنان اللبنية' : 'مخطط الأسنان الدائمة'} style={{ maxWidth: `${Math.round(layout.width * 1.45)}px` }}>
        <defs>
          <linearGradient id={`${uid}-enamel`} x1="0" y1="0" x2="0" y2="1">
            <stop offset="0" stopColor="#efe3cc" />
            <stop offset="0.28" stopColor="#fbf7ef" />
            <stop offset="0.72" stopColor="#ffffff" />
            <stop offset="1" stopColor="#e6edf6" />
          </linearGradient>
          <linearGradient id={`${uid}-round`} x1="0" y1="0" x2="1" y2="0">
            <stop offset="0" stopColor="#a08a68" stopOpacity="0.32" />
            <stop offset="0.24" stopColor="#a08a68" stopOpacity="0" />
            <stop offset="0.76" stopColor="#a08a68" stopOpacity="0" />
            <stop offset="1" stopColor="#a08a68" stopOpacity="0.32" />
          </linearGradient>
          <linearGradient id={`${uid}-selected`} x1="0" y1="0" x2="0" y2="1">
            <stop offset="0" stopColor="#c3dbee" />
            <stop offset="0.6" stopColor="#f1f7fc" />
            <stop offset="1" stopColor="#e0edf7" />
          </linearGradient>
          <linearGradient id={`${uid}-gum-upper`} x1="0" y1="0" x2="0" y2="1">
            <stop offset="0" stopColor="#ee9fae" />
            <stop offset="1" stopColor="#f7c3cc" />
          </linearGradient>
          <linearGradient id={`${uid}-gum-lower`} x1="0" y1="1" x2="0" y2="0">
            <stop offset="0" stopColor="#ee9fae" />
            <stop offset="1" stopColor="#f7c3cc" />
          </linearGradient>
          <filter id={`${uid}-glow`} x="-40%" y="-40%" width="180%" height="180%">
            <feDropShadow dx="0" dy="0" stdDeviation="3" floodColor="#296da5" floodOpacity="0.5" />
          </filter>
          <filter id={`${uid}-soft`} x="-10%" y="-10%" width="120%" height="140%">
            <feDropShadow dx="0" dy="1.5" stdDeviation="1.5" floodColor="#7a5a3a" floodOpacity="0.18" />
          </filter>
        </defs>

        <line className="midline" x1={layout.midline} x2={layout.midline} y1={6} y2={layout.height - 6} />
        {layout.quadrants.map((q) => (
          <text key={q.key} className="quadrant-caption" x={q.x} y={q.y + 13} textAnchor="middle" aria-hidden="true">
            {q.label}
          </text>
        ))}
        {layout.teeth.map((t) => (
          <ToothShape key={t.id} tooth={t} selected={selected.includes(t.id)} uid={uid} onToggle={onToggle} />
        ))}
        <path className="gum" d={layout.gums.upper} fill={`url(#${uid}-gum-upper)`} />
        <path className="gum" d={layout.gums.lower} fill={`url(#${uid}-gum-lower)`} />
      </svg>
      <div className="tooth-legend" aria-hidden="true">
        <span>يمين المريض</span>
        <span>يسار المريض</span>
      </div>
    </div>
  );
}

function ToothShape({ tooth, selected, uid, onToggle }: { tooth: ChartTooth; selected: boolean; uid: string; onToggle: (id: string) => void }) {
  const { x, y, width, height } = tooth;
  // Upper crowns are drawn as defined (cervical line up); lower crowns are mirrored so their biting edge faces the upper jaw.
  const transform = tooth.jaw === 'upper'
    ? `translate(${x} ${y}) scale(${width / 100} ${height / 100})`
    : `translate(${x} ${y + height}) scale(${width / 100} ${-height / 100})`;
  const name = `السن ${toothName(tooth.id)}`;
  const hitTop = Math.min(y, tooth.pillY);
  const hitBottom = Math.max(y + height, tooth.pillY + 18);

  function key(event: KeyboardEvent) {
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      onToggle(tooth.id);
    }
  }

  return (
    <g className={`tooth-shape${selected ? ' selected' : ''}`} role="checkbox" aria-checked={selected} aria-label={name} tabIndex={0}
      onClick={() => onToggle(tooth.id)} onKeyDown={key}>
      <title>{name}</title>
      <rect className="tooth-hit" x={x} y={hitTop} width={width} height={hitBottom - hitTop} />
      <g transform={transform}>
        <path className="tooth-body" d={toothPaths[tooth.kind]} fill={`url(#${uid}-${selected ? 'selected' : 'enamel'})`}
          filter={`url(#${uid}-${selected ? 'glow' : 'soft'})`} vectorEffect="non-scaling-stroke" />
        <path className="tooth-round" d={toothPaths[tooth.kind]} fill={`url(#${uid}-round)`} />
        {tooth.kind === 'molar' && <path className="tooth-groove" d={molarGroove} vectorEffect="non-scaling-stroke" />}
        <path className="tooth-shine" d={toothHighlight} vectorEffect="non-scaling-stroke" />
      </g>
      <rect className="tooth-pill" x={x + width / 2 - 13} y={tooth.pillY} width={26} height={18} rx={9} />
      <text className="tooth-number" x={x + width / 2} y={tooth.pillY + 13} textAnchor="middle">
        {tooth.label}
      </text>
    </g>
  );
}
