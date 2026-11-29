// The Doctor's visual tooth chart (Owner decisions 2026-11-01 and 2026-11-13). The API, the database and every stored case keep the FDI
// tooth codes (permanent 11–48, primary 51–85) that the server validates; they are the stable identity of a tooth. This module is the
// single UI mapping to what the Doctor reads — quadrant numbering: each of the four quadrants counts its permanent teeth 1–8 and its
// baby teeth A–E from the midline outwards — and the geometry of the drawn chart: crowns set in a scalloped gum line, as the dentist
// faces the patient. A label alone («1») names four different teeth, so every saved tooth is shown with its quadrant («علوي يمين — 1»).
// Display only: nothing here is persisted.
import type { ProcedureType } from '../api/task3';

export type Dentition = 'permanent' | 'primary';
export type ToothKind = 'central' | 'lateral' | 'canine' | 'premolar' | 'molar';
export type Jaw = 'upper' | 'lower';
/** The patient's own right and left (the patient's right is on the viewer's left in the chart). */
export type Quadrant = 'upperRight' | 'upperLeft' | 'lowerRight' | 'lowerLeft';

/** The quadrants in reading order, with the FDI quadrant digit of their permanent and their baby teeth. */
const quadrants: { key: Quadrant; label: string; jaw: Jaw; side: 'right' | 'left'; permanent: string; primary: string }[] = [
  { key: 'upperRight', label: 'علوي يمين', jaw: 'upper', side: 'right', permanent: '1', primary: '5' },
  { key: 'upperLeft', label: 'علوي يسار', jaw: 'upper', side: 'left', permanent: '2', primary: '6' },
  { key: 'lowerRight', label: 'سفلي يمين', jaw: 'lower', side: 'right', permanent: '4', primary: '8' },
  { key: 'lowerLeft', label: 'سفلي يسار', jaw: 'lower', side: 'left', permanent: '3', primary: '7' },
];

export const quadrantLabels = Object.fromEntries(quadrants.map((q) => [q.key, q.label])) as Record<Quadrant, string>;

/** Chart rows, left to right as the dentist faces the patient: the patient's right quadrant (far tooth first), then the left one. */
const permanentUpper = ['18', '17', '16', '15', '14', '13', '12', '11', '21', '22', '23', '24', '25', '26', '27', '28'];
const permanentLower = ['48', '47', '46', '45', '44', '43', '42', '41', '31', '32', '33', '34', '35', '36', '37', '38'];
const primaryUpper = ['55', '54', '53', '52', '51', '61', '62', '63', '64', '65'];
const primaryLower = ['85', '84', '83', '82', '81', '71', '72', '73', '74', '75'];

const known = new Set([...permanentUpper, ...permanentLower, ...primaryUpper, ...primaryLower]);

/** The quadrant of a stored FDI code (its first digit), or null for an unknown code. */
export function quadrantOf(id: string): Quadrant | null {
  return known.has(id) ? quadrants.find((q) => q.permanent === id[0] || q.primary === id[0])!.key : null;
}

/** The label inside its quadrant: 1–8 for a permanent tooth, A–E for a baby tooth, counted from the midline (an unknown code is shown as stored). */
export function toothLabel(id: string): string {
  if (!known.has(id)) {
    return id;
  }
  const position = Number(id[1]);
  return dentitionOf(id) === 'primary' ? String.fromCharCode(64 + position) : String(position);
}

/** The tooth as the Doctor reads it anywhere outside the chart: «علوي يمين — 1». Never the bare label, which four teeth share. */
export function toothName(id: string): string {
  const quadrant = quadrantOf(id);
  return quadrant ? `${quadrantLabels[quadrant]} — ${toothLabel(id)}` : id;
}

/** The stored FDI code of a label in a quadrant («1»–«8», «A»–«E»), or null. */
export function toothId(quadrant: Quadrant, label: string): string | null {
  const q = quadrants.find((x) => x.key === quadrant)!;
  const text = label.trim().toUpperCase();
  const id = /^[1-8]$/.test(text) ? q.permanent + text : /^[A-E]$/.test(text) ? q.primary + String(text.charCodeAt(0) - 64) : '';
  return known.has(id) ? id : null;
}

/** Stored teeth as the Doctor reads them, grouped by quadrant: «علوي يمين — 1، 2 · سفلي يسار — 6». */
export function teethText(teeth: readonly string[]): string {
  const sorted = sortTeeth(teeth);
  const groups = quadrants
    .map((q) => ({ label: q.label, items: sorted.filter((t) => quadrantOf(t) === q.key).map(toothLabel) }))
    .filter((g) => g.items.length > 0)
    .map((g) => `${g.label} — ${g.items.join('، ')}`);
  return [...groups, ...sorted.filter((t) => quadrantOf(t) === null)].join(' · ');
}

/** Where a case is recorded, as text: its teeth by quadrant and / or its area (a case recorded earlier may have an area instead of teeth). */
export function caseWhere(teeth: readonly string[], area: string | null | undefined): string {
  return [teethText(teeth), area ?? ''].filter(Boolean).join(' · ');
}

/** Teeth in reading order: quadrant by quadrant (upper right, upper left, lower right, lower left), each from the midline outwards. */
export function sortTeeth(teeth: readonly string[]): string[] {
  const rank = (id: string) => {
    const quadrant = quadrantOf(id);
    return quadrant === null ? 9999 : quadrants.findIndex((q) => q.key === quadrant) * 100 + (dentitionOf(id) === 'primary' ? 50 : 0) + Number(id[1]);
  };
  return [...teeth].sort((a, b) => rank(a) - rank(b));
}

export function dentitionOf(id: string): Dentition {
  return Number(id[0]) >= 5 ? 'primary' : 'permanent';
}

/** The treatment decides the teeth: «أطفال» → baby teeth only, every other treatment → permanent teeth only. */
export function dentitionFor(pediatric: boolean): Dentition {
  return pediatric ? 'primary' : 'permanent';
}

/** When the treatment changes between «أطفال» and another group, teeth of the other dentition are dropped from the selection. */
export function teethForFlow(teeth: readonly string[], pediatric: boolean): string[] {
  return teeth.filter((t) => dentitionOf(t) === dentitionFor(pediatric));
}

/** The tooth step once the treatment is known (Owner decision 2026-11-01: the treatment type is chosen first). */
export type ToothStep =
  | { state: 'choose-treatment' }
  | { state: 'no-tooth' }
  | { state: 'chart'; dentition: Dentition; mode: 'single' | 'required' | 'optional'; allowArea: boolean };

/** Treatment groups that never show the dental chart, even before their procedure is picked (Owner decision 2026-11-13). */
const noToothGroups = ['cleaning', 'ortho'];

/**
 * Nothing before a treatment group is chosen; then «أطفال» shows the baby teeth (A–E per quadrant) and every other group the permanent
 * teeth (1–8 per quadrant). The procedure's own catalog rule decides one tooth / several / optional with an area. A treatment that is
 * not recorded on a tooth (cleaning and cosmetic: the whole mouth; Orthodontics) has no tooth step at all — «no-tooth».
 */
export function toothStep(groupKey: string, type: ProcedureType | undefined): ToothStep {
  if (!groupKey) {
    return { state: 'choose-treatment' };
  }
  if (noToothGroups.includes(groupKey)) {
    return { state: 'no-tooth' };
  }
  const dentition = dentitionFor(groupKey === 'pediatric');
  if (!type) {
    return { state: 'chart', dentition, mode: 'optional', allowArea: false };
  }
  const rule = type.optionDefinition.teeth;
  return rule === 'none'
    ? { state: 'no-tooth' }
    : { state: 'chart', dentition, mode: rule, allowArea: rule === 'optional' && type.optionDefinition.area !== 'none' };
}

export function toothKind(id: string): ToothKind {
  const position = Number(id[1]);
  if (position === 1) {
    return 'central';
  }
  if (position === 2) {
    return 'lateral';
  }
  if (position === 3) {
    return 'canine';
  }
  return dentitionOf(id) === 'primary' || position >= 6 ? 'molar' : 'premolar';
}

// ---------- Chart geometry ----------

export interface ChartTooth {
  id: string;
  /** The label on the tooth's pill: 1–8 or A–E inside its quadrant. */
  label: string;
  quadrant: Quadrant;
  kind: ToothKind;
  jaw: Jaw;
  /** The crown box; the cervical part (top of an upper crown, bottom of a lower one) is covered by the gum. */
  x: number;
  y: number;
  width: number;
  height: number;
  /** The tooth's number pill. */
  pillY: number;
}

/** The caption of one quadrant, centred over (upper jaw) or under (lower jaw) its teeth. */
export interface ChartQuadrant {
  key: Quadrant;
  label: string;
  jaw: Jaw;
  /** Centre of the quadrant's teeth. */
  x: number;
  y: number;
}

export interface ChartLayout {
  dentition: Dentition;
  width: number;
  height: number;
  /** x of the midline between the patient's right and left. */
  midline: number;
  teeth: ChartTooth[];
  quadrants: ChartQuadrant[];
  /** The gum bands (scalloped around every crown). */
  gums: Record<Jaw, string>;
}

type Size = Record<ToothKind, [number, number]>;

/** Crown sizes [width, height] per jaw: upper centrals are the widest incisors, lower incisors the narrowest teeth, canines the longest. */
const sizes: Record<Dentition, Record<Jaw, Size>> = {
  permanent: {
    upper: { central: [40, 78], lateral: [32, 68], canine: [34, 78], premolar: [32, 66], molar: [44, 62] },
    lower: { central: [28, 64], lateral: [30, 66], canine: [33, 74], premolar: [32, 64], molar: [46, 60] },
  },
  primary: {
    upper: { central: [40, 64], lateral: [33, 58], canine: [37, 64], premolar: [46, 54], molar: [46, 54] },
    lower: { central: [31, 56], lateral: [32, 58], canine: [36, 62], premolar: [48, 52], molar: [48, 52] },
  },
};

const margin = 18;
const gap = 1.5;
const midGap = 4;
const pillHeight = 18;
const captionHeight = 18;
const curve = 10;
/** Share of the crown box hidden under the gum at the tooth's centre, and how far the papilla reaches between two teeth. */
const gumCover = 0.2;
const papilla = 0.17;

/**
 * The chart as the dentist faces the patient: the patient's right is on the viewer's left, so each jaw reads 8 … 1 | 1 … 8 (baby teeth
 * E … A | A … E) from the viewer's left; upper crowns point down, lower crowns point up, both arches follow a gentle smile curve and
 * sit in a scalloped gum band. Each quadrant has its caption over (upper) or under (lower) its teeth.
 */
export function chartLayout(dentition: Dentition): ChartLayout {
  const upper = dentition === 'permanent' ? permanentUpper : primaryUpper;
  const lower = dentition === 'permanent' ? permanentLower : primaryLower;
  const size = (id: string, jaw: Jaw) => sizes[dentition][jaw][toothKind(id)];
  const rowWidth = (row: string[], jaw: Jaw) => row.reduce((sum, id) => sum + size(id, jaw)[0], 0) + gap * (row.length - 2) + midGap;
  const width = Math.max(rowWidth(upper, 'upper'), rowWidth(lower, 'lower')) + margin * 2;
  const midline = width / 2;
  const maxHeight = (jaw: Jaw) => Math.max(...Object.values(sizes[dentition][jaw]).map(([, h]) => h));

  const upperCaption = 4;
  const upperPill = upperCaption + captionHeight + 4;
  const upperGumTop = upperPill + pillHeight + 8;
  const upperCervical = upperGumTop + curve + 12;
  const lowerEdge = upperCervical + maxHeight('upper') + 16;
  const lowerCervical = lowerEdge + maxHeight('lower');
  const lowerGumBottom = lowerCervical + curve + 12;
  const lowerPill = lowerGumBottom + 8;
  const lowerCaption = lowerPill + pillHeight + 4;

  const place = (row: string[], jaw: Jaw): ChartTooth[] => {
    let x = midline - rowWidth(row, jaw) / 2;
    return row.map((id, i) => {
      const [w, h] = size(id, jaw);
      const spread = Math.min(1, Math.abs(x + w / 2 - midline) / (midline - margin));
      const lift = curve * spread * spread;
      const tooth: ChartTooth = {
        id, label: toothLabel(id), quadrant: quadrantOf(id)!, kind: toothKind(id), jaw, x, width: w, height: h,
        y: jaw === 'upper' ? upperCervical - lift : lowerCervical + lift - h,
        pillY: jaw === 'upper' ? upperPill : lowerPill,
      };
      x += w + (i === row.length / 2 - 1 ? midGap : gap);
      return tooth;
    });
  };

  const upperTeeth = place(upper, 'upper');
  const lowerTeeth = place(lower, 'lower');
  const teeth = [...upperTeeth, ...lowerTeeth];
  const captions = quadrants.map((q): ChartQuadrant => {
    const own = teeth.filter((t) => t.quadrant === q.key);
    const left = Math.min(...own.map((t) => t.x));
    const right = Math.max(...own.map((t) => t.x + t.width));
    return { key: q.key, label: q.label, jaw: q.jaw, x: (left + right) / 2, y: q.jaw === 'upper' ? upperCaption : lowerCaption };
  });
  return {
    dentition, width, height: lowerCaption + captionHeight + 4, midline, teeth, quadrants: captions,
    gums: { upper: gumPath(upperTeeth, 'upper', upperGumTop), lower: gumPath(lowerTeeth, 'lower', lowerGumBottom) },
  };
}

const round = (n: number) => Math.round(n * 10) / 10;

/**
 * A gum band whose edge arches over every crown (the gingival margin) and dips between neighbours (the papillae). `base` is the band's
 * outer edge (top for the upper jaw, bottom for the lower one).
 */
function gumPath(row: ChartTooth[], jaw: Jaw, base: number): string {
  const up = jaw === 'upper' ? 1 : -1;
  const marginAt = (t: ChartTooth) => (jaw === 'upper' ? t.y + t.height * gumCover : t.y + t.height * (1 - gumCover));
  const papillaAt = (a: ChartTooth, b: ChartTooth) => {
    const deeper = jaw === 'upper' ? Math.max(marginAt(a), marginAt(b)) : Math.min(marginAt(a), marginAt(b));
    return deeper + up * papilla * Math.min(a.height, b.height);
  };
  const first = row[0]!;
  const last = row[row.length - 1]!;
  const left = first.x - 10;
  const right = last.x + last.width + 10;
  const parts = [`M${round(left)} ${round(base + up * 14)}`, `Q${round(left)} ${round(base)} ${round(left + 14)} ${round(base)}`,
    `L${round(right - 14)} ${round(base)}`, `Q${round(right)} ${round(base)} ${round(right)} ${round(base + up * 14)}`];
  // Back along the scalloped edge, from the last tooth to the first.
  const edge: string[] = [`L${round(right)} ${round(marginAt(last) + up * 4)}`];
  let previous = marginAt(last) + up * 4;
  for (let i = row.length - 1; i >= 0; i--) {
    const t = row[i]!;
    const next = i > 0 ? papillaAt(row[i - 1]!, t) : marginAt(first) + up * 4;
    const control = 2 * marginAt(t) - (previous + next) / 2 - up * 2;
    edge.push(`Q${round(t.x + t.width / 2)} ${round(control)} ${round(i > 0 ? t.x : left)} ${round(next)}`);
    previous = next;
  }
  return [...parts, ...edge, 'Z'].join(' ');
}

/**
 * Crown outlines in a 100 × 100 box, cervical line at the top (under the gum) and the biting edge at the bottom — an upper tooth seen
 * from the front; the chart mirrors them vertically for the lower jaw.
 */
export const toothPaths: Record<ToothKind, string> = {
  central: 'M16 0 L84 0 C92 24 96 54 94 82 C93 94 85 100 72 99 L28 99 C15 100 7 94 6 82 C4 54 8 24 16 0 Z',
  lateral: 'M18 0 L82 0 C90 24 95 54 92 80 C90 94 80 100 66 99 L34 99 C20 100 10 94 8 80 C5 54 10 24 18 0 Z',
  canine: 'M17 0 L83 0 C93 24 97 52 91 72 C86 86 66 96 50 100 C34 96 14 86 9 72 C3 52 7 24 17 0 Z',
  premolar: 'M15 0 L85 0 C95 24 98 54 93 76 C88 92 70 99 50 100 C30 99 12 92 7 76 C2 54 5 24 15 0 Z',
  molar: 'M9 0 L91 0 C99 24 100 56 96 78 C93 92 83 99 72 95 C64 100 56 99 50 94 C44 99 36 100 28 95 C17 99 7 92 4 78 C0 56 1 24 9 0 Z',
};

/** Surface details in the same box: the enamel highlight of every crown and the buccal groove of a molar. */
export const toothHighlight = 'M30 26 C26 44 27 64 33 82';
export const molarGroove = 'M50 34 C48 52 49 70 50 90';
