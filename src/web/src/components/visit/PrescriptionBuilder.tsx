import { useMemo, useState } from 'react';
import { api } from '../../api/client';
import type { CatalogProduct, MedicationForm, Prescription, PrescriptionCatalog } from '../../api/task3';
import {
  categoryOptions, doseChoices, drugChoices, existingMedicine, formLabels, instructionChoices, isLocalCode, itemCells, medicineCategoryOptions,
  newMedicineBody, newMedicineProblem, presetFor, rowDefaults, rowItem, strengthOptions, withCurrent, type DraftItem, type NewMedicine, type RowChoice,
} from '../../lib/prescriptions';
import { useLoad } from '../../lib/useLoad';
import { ErrorBanner } from '../Form';
import { Badge, Loading } from '../ui';
import { Icon } from '../ui/Icon';

/** A compact labelled dropdown of the row. */
function Pick({ label, value, options, onChange, placeholder, disabled = false, wide = false }: {
  label: string;
  value: string;
  options: { value: string; label: string }[];
  onChange: (value: string) => void;
  placeholder?: string;
  disabled?: boolean;
  wide?: boolean;
}) {
  return (
    <label className={`rx-field${wide ? ' wide' : ''}`}>
      <span>{label}</span>
      <select value={value} disabled={disabled} onChange={(e) => onChange(e.target.value)}>
        {placeholder !== undefined && (
          <option value="" disabled={value !== ''}>
            {placeholder}
          </option>
        )}
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </select>
    </label>
  );
}

const plain = (values: string[]) => values.map((v) => ({ value: v, label: v }));

/** Boxes 4–7 (times per day, duration, quantity, instructions): specific to this prescription, never stored in the catalog. */
function Regimen({ catalog, row, quantities, instructions, onChange, disabled }: {
  catalog: PrescriptionCatalog;
  row: RowChoice;
  quantities: string[];
  instructions: string[];
  onChange: (row: RowChoice) => void;
  disabled: boolean;
}) {
  return (
    <>
      <Pick label="عدد المرات" value={row.frequency} placeholder="—" disabled={disabled} options={plain(withCurrent(catalog.choices.frequencies, row.frequency))}
        onChange={(frequency) => onChange({ ...row, frequency })} />
      <Pick label="المدة" value={row.duration} placeholder="—" disabled={disabled} options={plain(withCurrent(catalog.choices.durations, row.duration))}
        onChange={(duration) => onChange({ ...row, duration })} />
      <Pick label="الكمية" value={row.dose} placeholder="—" disabled={disabled} options={plain(withCurrent(quantities, row.dose))}
        onChange={(dose) => onChange({ ...row, dose })} />
      <Pick label="التعليمات" value={row.instruction} wide disabled={disabled}
        options={[{ value: '', label: 'بدون' }, ...plain(withCurrent(instructions, row.instruction))]} onChange={(instruction) => onChange({ ...row, instruction })} />
    </>
  );
}

const emptyRow: RowChoice = { frequency: '', duration: '', dose: '', instruction: '' };

type RowStart = ReturnType<typeof presetFor>;

/** The main path: one row — category → drug → strength / form → times per day → duration → quantity → instructions → «إضافة». */
function CatalogRow({ catalog, start, onAdd }: { catalog: PrescriptionCatalog; start: RowStart | null; onAdd: (item: DraftItem) => void }) {
  const [category, setCategory] = useState(start?.category ?? '');
  const [drug, setDrug] = useState(start?.drug ?? '');
  const [strengthKey, setStrengthKey] = useState(start?.strengthKey ?? '');
  const [row, setRow] = useState<RowChoice>(start?.row ?? emptyRow);

  const drugs = useMemo(() => drugChoices(catalog, category), [catalog, category]);
  const strengths = useMemo(() => (drug ? strengthOptions(catalog, category, drug) : []), [catalog, category, drug]);
  const option = strengths.find((s) => s.key === strengthKey) ?? null;

  function pickCategory(next: string) {
    setCategory(next);
    setDrug('');
    setStrengthKey('');
    setRow(emptyRow);
  }

  /** Choosing the drug preselects its first strength and its own defaults: the usual case is one more tap on «إضافة». */
  function pickDrug(next: string) {
    const first = strengthOptions(catalog, category, next)[0];
    setDrug(next);
    setStrengthKey(first?.key ?? '');
    setRow(first ? rowDefaults(first.product) : emptyRow);
  }

  function pickStrength(key: string) {
    const next = strengths.find((s) => s.key === key);
    setStrengthKey(key);
    if (next && next.product.code !== option?.product.code) {
      setRow(rowDefaults(next.product));
    }
  }

  function add() {
    if (option) {
      onAdd(rowItem(option, row));
      setDrug('');
      setStrengthKey('');
      setRow(emptyRow);
    }
  }

  return (
    <div className="rx-row" role="group" aria-label="إضافة دواء إلى روشتة العلاج">
      <Pick label="فئة الدواء" value={category} placeholder="اختر الفئة" wide options={categoryOptions(catalog).map((c) => ({ value: c.code, label: c.label }))}
        onChange={pickCategory} />
      <Pick label="الدواء" value={drug} placeholder={category ? 'اختر الدواء' : 'اختر الفئة أولاً'} wide disabled={!category} options={drugs} onChange={pickDrug} />
      <Pick label="الجرعة / التركيز / الشكل" value={strengthKey} placeholder="—" wide disabled={!drug}
        options={strengths.map((s) => ({ value: s.key, label: s.label }))} onChange={pickStrength} />
      <Regimen catalog={catalog} row={row} disabled={!option} quantities={option ? doseChoices(catalog, option.product) : []}
        instructions={option ? instructionChoices(catalog, option.product) : []} onChange={setRow} />
      <button type="button" className="rx-add" disabled={!option} onClick={add}>
        + إضافة
      </button>
    </div>
  );
}

const forms = Object.keys(formLabels) as MedicationForm[];

/**
 * «إضافة علاج غير موجود» (Owner decision 2026-11-01): the Doctor adds the medicine to the clinic's own catalog once — category, name,
 * form, strength — and it is then chosen like any listed medicine, now and in later prescriptions. A medicine that is already listed
 * is not added again: the Doctor is sent to it.
 */
function NewMedicineForm({ catalog, onReady, onClose }: { catalog: PrescriptionCatalog; onReady: (product: CatalogProduct, added: boolean) => void; onClose: () => void }) {
  const [medicine, setMedicine] = useState<NewMedicine>({ category: '', name: '', form: 'Tablet', strength: '' });
  const [problem, setProblem] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const listed = existingMedicine(catalog, medicine);

  async function save() {
    setError(null);
    const missing = newMedicineProblem(medicine);
    setProblem(missing);
    if (missing) {
      return;
    }
    if (listed) {
      onReady(listed, false);
      return;
    }
    setBusy(true);
    try {
      onReady(await api.post<CatalogProduct>('/api/doctor/prescription-catalog/medicines', newMedicineBody(medicine)), true);
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="rx-new">
      <h4>
        <Icon name="pill" size={16} /> إضافة علاج غير موجود
        <span className="hint">يُحفظ في قائمة أدوية العيادة ويظهر لاحقاً ضمن فئته.</span>
      </h4>
      <div className="rx-row rx-new-row" role="group" aria-label="إضافة علاج غير موجود">
        <Pick label="فئة الدواء" value={medicine.category} placeholder="اختر الفئة" wide
          options={medicineCategoryOptions(catalog).map((c) => ({ value: c.code, label: c.label }))} onChange={(category) => setMedicine({ ...medicine, category })} />
        <label className="rx-field wide">
          <span>اسم الدواء</span>
          <input value={medicine.name} maxLength={120} onChange={(e) => setMedicine({ ...medicine, name: e.target.value })} placeholder="الاسم التجاري" />
        </label>
        <Pick label="الشكل" value={medicine.form} options={forms.map((f) => ({ value: f, label: formLabels[f] }))}
          onChange={(form) => setMedicine({ ...medicine, form: form as MedicationForm })} />
        <label className="rx-field">
          <span>الجرعة / التركيز</span>
          <input value={medicine.strength} maxLength={60} onChange={(e) => setMedicine({ ...medicine, strength: e.target.value })} placeholder="مثال: 250 mg" />
        </label>
        <button type="button" className="rx-add" disabled={busy} onClick={() => void save()}>
          {listed ? 'اختياره من القائمة' : 'حفظ في القائمة'}
        </button>
      </div>
      {listed && <p className="hint">هذا الدواء موجود بالفعل في القائمة ({listed.brand}). اختياره بدلاً من إضافته مرة أخرى.</p>}
      {problem && (
        <div className="error" role="alert">
          {problem}
        </div>
      )}
      <ErrorBanner error={error} />
      <button type="button" className="link" onClick={onClose}>
        رجوع
      </button>
    </div>
  );
}

/**
 * «روشتة العلاج» (Owner decisions 2026-11-01): one clean row per medicine, chosen from the catalog — no company step, no typing — with
 * the added medicines as compact lines and a secondary «إضافة علاج غير موجود» that adds an unlisted medicine to the clinic catalog.
 * Used to create, edit (open Visit) and correct (own finalized Visit, with a reason); the Prescription routes and rules are unchanged.
 */
export function PrescriptionBuilder({ initial, withReason = false, onSave, onCancel }: {
  initial?: Prescription;
  withReason?: boolean;
  onSave: (body: object) => Promise<void>;
  onCancel: () => void;
}) {
  const { data: catalog, error: catalogError, reload: reloadCatalog } = useLoad<PrescriptionCatalog>('/api/doctor/prescription-catalog');
  const [items, setItems] = useState<DraftItem[]>(initial?.items.map((i) => ({
    id: i.id, medicationName: i.medicationName, dosage: i.dosage, frequency: i.frequency, duration: i.duration, instructions: i.instructions,
    catalogCode: i.catalogCode,
  })) ?? []);
  const [notes, setNotes] = useState(initial?.generalNotes ?? '');
  const [reason, setReason] = useState('');
  const [adding, setAdding] = useState(false);
  const [start, setStart] = useState<{ key: number; value: RowStart | null; added: string | null }>({ key: 0, value: null, added: null });
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  /** The new (or already listed) medicine opens in the row; the Doctor completes this prescription's regimen and taps «إضافة». */
  async function medicineReady(product: CatalogProduct, added: boolean) {
    if (added) {
      await reloadCatalog();
    }
    setAdding(false);
    setStart((s) => ({ key: s.key + 1, value: presetFor(product), added: added ? product.variants[0]?.displayName ?? product.brand : null }));
  }

  async function save() {
    setError(null);
    setBusy(true);
    try {
      await onSave({
        generalNotes: notes.trim() || null,
        items,
        ...(withReason ? { reason: reason.trim() || null } : {}),
      });
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="rx-builder">
      <div className="rx-added">
        <h4>
          <Icon name="pill" size={16} /> أدوية روشتة العلاج <span className="count-pill">{items.length}</span>
        </h4>
        {items.length === 0 ? (
          <p className="hint">لم يُضف أي دواء بعد — اختر الفئة ثم الدواء من الصف أدناه.</p>
        ) : (
          <ol className="rx-lines">
            {items.map((item, i) => (
              <li key={`${item.id ?? 'new'}-${i}`}>
                <span className="rx-index">{i + 1}</span>
                <strong className="ltr">{item.medicationName}</strong>
                {isLocalCode(item.catalogCode) && <Badge tone="info">مضاف محلياً</Badge>}
                {!item.catalogCode && <Badge tone="warning">مخصص</Badge>}
                <span className="rx-cells">
                  {itemCells(item).map((cell, c) => (
                    <span key={c}>{cell}</span>
                  ))}
                </span>
                <button type="button" className="link danger" onClick={() => setItems(items.filter((_, j) => j !== i))}>
                  إزالة
                </button>
              </li>
            ))}
          </ol>
        )}
      </div>

      <ErrorBanner error={catalogError} />
      {!catalog && !catalogError && <Loading />}
      {catalog && !adding && (
        <>
          {start.added && <div className="ok">أُضيف «{start.added}» إلى قائمة أدوية العيادة؛ أكمل عدد المرات والمدة ثم اضغط «إضافة».</div>}
          <CatalogRow key={start.key} catalog={catalog} start={start.value} onAdd={(item) => setItems([...items, item])} />
          <button type="button" className="secondary rx-fallback" onClick={() => setAdding(true)}>
            + إضافة علاج غير موجود
          </button>
        </>
      )}
      {catalog && adding && <NewMedicineForm catalog={catalog} onReady={(p, added) => void medicineReady(p, added)} onClose={() => setAdding(false)} />}

      <label className="field">
        <span>ملاحظات عامة على روشتة العلاج (اختياري)</span>
        <textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} />
      </label>
      {withReason && (
        <label className="field">
          <span>سبب التصحيح</span>
          <input value={reason} onChange={(e) => setReason(e.target.value)} />
        </label>
      )}
      <ErrorBanner error={error} />
      <div className="actions">
        <button type="button" onClick={() => void save()} disabled={busy || items.length === 0}>
          حفظ روشتة العلاج
        </button>
        <button type="button" className="ghost" onClick={onCancel}>
          إلغاء
        </button>
      </div>
    </div>
  );
}
