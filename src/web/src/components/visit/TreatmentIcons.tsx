import type { ReactNode } from 'react';

// One consistent illustration style for the treatment groups (Owner decision 2026-11-01): white enamel, pink gum, clinic blue accents,
// steel instruments, the same outline weight everywhere. Decorative only (aria-hidden); the card's text names the treatment.

const enamel = { fill: '#ffffff', stroke: '#8aa3c0', strokeWidth: 1.6, strokeLinejoin: 'round' as const };
const gum = { fill: '#f5bcc6', stroke: '#e48c9b', strokeWidth: 1.4, strokeLinejoin: 'round' as const };
const steel = { fill: '#c5cfdb', stroke: '#7c8b9d', strokeWidth: 1.4, strokeLinejoin: 'round' as const };
const blue = '#296da5';

/** A molar with its roots (64 × 64 box). */
const molar = 'M22 10 C16 10 13 14 13 20 C13 26 15 30 16 35 C17 41 17 54 21 54 C25 54 25 44 27 40 C28 38 30 38 32 38 C34 38 36 38 37 40 '
  + 'C39 44 39 54 43 54 C47 54 47 41 48 35 C49 30 51 26 51 20 C51 14 48 10 42 10 C38 10 36 12 32 12 C28 12 26 10 22 10 Z';
const babyTooth = 'M22 14 C16 14 14 18 14 23 C14 29 17 33 18 38 C19 43 20 48 23 48 C26 48 26 42 28 39 C29 37.5 30.5 37.5 32 37.5 C33.5 37.5 35 37.5 36 39 '
  + 'C38 42 38 48 41 48 C44 48 45 43 46 38 C47 33 50 29 50 23 C50 18 48 14 42 14 C38 14 36 16 32 16 C28 16 26 14 22 14 Z';
const sparkle = (cx: number, cy: number, r: number) =>
  `M${cx} ${cy - r} L${cx + r * 0.28} ${cy - r * 0.28} L${cx + r} ${cy} L${cx + r * 0.28} ${cy + r * 0.28} L${cx} ${cy + r} `
  + `L${cx - r * 0.28} ${cy + r * 0.28} L${cx - r} ${cy} L${cx - r * 0.28} ${cy - r * 0.28} Z`;
const crown = (cx: number) => `M${cx - 8} 17 C${cx - 9} 11 ${cx + 9} 11 ${cx + 8} 17 C${cx + 10} 25 ${cx + 9} 33 ${cx + 6} 39 L${cx - 6} 39 `
  + `C${cx - 9} 33 ${cx - 10} 25 ${cx - 8} 17 Z`;
const incisor = (dx: number) => `M${10 + dx} 14 C${10 + dx} 10 ${30 + dx} 10 ${30 + dx} 14 C${32 + dx} 26 ${31 + dx} 40 ${28 + dx} 48 `
  + `C${26 + dx} 52 ${14 + dx} 52 ${12 + dx} 48 C${9 + dx} 40 ${8 + dx} 26 ${10 + dx} 14 Z`;

const art: Record<string, ReactNode> = {
  // علاج العصب: the pulp chamber and canals, with an endodontic file entering the tooth
  endo: (
    <>
      <path d={molar} {...enamel} />
      <path d="M24 19 C24 16 40 16 40 19 C40 23 37 25 36 28 L35 50 C35 51.5 33.6 51.5 33.6 50 L33 30 L31 30 L30.4 50 C30.4 51.5 29 51.5 29 50 L28 28 C27 25 24 23 24 19 Z"
        fill="#ef7d8f" stroke="#d65a6f" strokeWidth={1} />
      <path d="M47 3 L38 21" stroke={blue} strokeWidth={2.4} strokeLinecap="round" />
      <circle cx={48} cy={3.5} r={3} fill={blue} />
    </>
  ),
  // الحشو: a restored occlusal surface
  filling: (
    <>
      <path d={molar} {...enamel} />
      <path d="M21 15 C25 19.5 39 19.5 43 15 C43 21 38 24.5 32 24.5 C26 24.5 21 21 21 15 Z" fill="#96bede" stroke={blue} strokeWidth={1.3} />
      <path d="M26 19 C28 20.5 31 21 33 21" stroke="#ffffff" strokeWidth={1.4} strokeLinecap="round" fill="none" />
    </>
  ),
  // الخلع: the tooth lifted out of the gum
  extraction: (
    <>
      <path d="M6 50 C14 44 24 44 32 48 C40 44 50 44 58 50 L58 58 C58 60 6 60 6 58 Z" {...gum} />
      <path d={molar} {...enamel} transform="translate(2 -6) scale(0.86)" />
      <path d="M55 32 L55 12 M50 17 L55 12 L60 17" stroke={blue} strokeWidth={2.4} strokeLinecap="round" strokeLinejoin="round" fill="none" />
    </>
  ),
  // أطفال: a small baby tooth with a gentle smile
  pediatric: (
    <>
      <path d={babyTooth} {...enamel} />
      <path d="M26 25 Q32 30.5 38 25" stroke={blue} strokeWidth={1.8} strokeLinecap="round" fill="none" />
      <path d={sparkle(51, 10, 6)} fill="#f2b84b" />
    </>
  ),
  // زراعة: crown, abutment and threaded implant fixture in the gum
  implant: (
    <>
      <path d="M26 27 L38 27 L36 52 C35 56 29 56 28 52 Z" {...steel} />
      <path d="M25.6 32 L38.4 30.4 M26 37 L38 35.4 M26.5 42 L37.5 40.4 M27 47 L37 45.4" stroke="#7c8b9d" strokeWidth={1.3} />
      <path d="M8 27 C20 23 44 23 56 27 L56 33 C44 29 20 29 8 33 Z" {...gum} />
      <rect x={28} y={20} width={8} height={6} rx={1} {...steel} />
      <path d="M19 9 C19 4 45 4 45 9 C47 15 46 20 42 22 L22 22 C18 20 17 15 19 9 Z" {...enamel} />
    </>
  ),
  // تركيبات ثابتة: a three-unit bridge on the gum
  fixed: (
    <>
      <path d="M5 38 C20 34 44 34 59 38 L59 48 C44 44 20 44 5 48 Z" {...gum} />
      <path d={crown(16)} {...enamel} />
      <path d={crown(48)} {...enamel} />
      <path d={crown(32)} fill="#e0edf7" stroke={blue} strokeWidth={1.6} strokeLinejoin="round" />
      <path d="M22 22 L26 22 M38 22 L42 22" stroke={blue} strokeWidth={2.2} strokeLinecap="round" />
    </>
  ),
  // تركيبات متحركة: a full denture — acrylic base and a row of teeth
  removable: (
    <>
      <path d="M5 13 C5 7 59 7 59 13 L59 25 C48 30 16 30 5 25 Z" {...gum} />
      {[0, 1, 2, 3, 4, 5].map((i) => (
        <rect key={i} x={8.5 + i * 7.9} y={i === 2 || i === 3 ? 22 : 23} width={7.3} height={i === 2 || i === 3 ? 19 : 16} rx={3.2} {...enamel} />
      ))}
      <path d="M5 13 C5 7 59 7 59 13 L59 22 C48 26 16 26 5 22 Z" fill="#f5bcc6" />
    </>
  ),
  // تنظيف وتجميل: a clean, shining tooth
  cleaning: (
    <>
      <path d={molar} {...enamel} />
      <path d="M20 17 C19 21 20 25 22 28" stroke="#c3dbee" strokeWidth={2.2} strokeLinecap="round" fill="none" />
      <path d={sparkle(51, 10, 8)} fill={blue} />
      <path d={sparkle(11, 31, 4.5)} fill="#629ac8" />
      <path d={sparkle(55, 30, 3.5)} fill="#96bff2" />
    </>
  ),
  // تقويم: brackets bonded on two teeth, joined by the arch wire
  ortho: (
    <>
      <path d={incisor(0)} {...enamel} />
      <path d={incisor(24)} {...enamel} />
      <rect x={15.5} y={25} width={9} height={9} rx={1.6} {...steel} />
      <rect x={39.5} y={25} width={9} height={9} rx={1.6} {...steel} />
      <path d="M4 29.5 C20 28.5 44 28.5 60 29.5" stroke={blue} strokeWidth={2.2} strokeLinecap="round" fill="none" />
    </>
  ),
  // أخرى: dental mirror and probe
  other: (
    <>
      <path d="M13 56 L33 27" stroke="#7c8b9d" strokeWidth={3.2} strokeLinecap="round" />
      <circle cx={38} cy={19} r={9.5} fill="#dbe8f8" stroke="#7c8b9d" strokeWidth={2.4} />
      <path d="M34 14 C35.5 12.5 37.5 12 39.5 12.5" stroke="#ffffff" strokeWidth={1.6} strokeLinecap="round" fill="none" />
      <path d="M51 57 L47 24 C46.5 19 50 15.5 54 17.5" stroke={blue} strokeWidth={2.4} strokeLinecap="round" fill="none" />
    </>
  ),
};

/** The illustration of a treatment group (`procedureGroups` keys); an unknown group gets the generic instruments. */
export function TreatmentIcon({ group, size = 56 }: { group: string; size?: number }) {
  return (
    <svg className="treatment-art" width={size} height={size} viewBox="0 0 64 64" aria-hidden="true" focusable="false">
      {art[group] ?? art.other}
    </svg>
  );
}

/** The groups that have their own illustration (kept in step with `procedureGroups`). */
export const illustratedGroups = Object.keys(art);
