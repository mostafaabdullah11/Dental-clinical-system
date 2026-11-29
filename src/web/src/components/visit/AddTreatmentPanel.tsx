import { useMemo, useState, type FormEvent } from 'react';
import { api } from '../../api/client';
import { label, stepLabels, type OptionField, type ProcedureType, type VisitDetail } from '../../api/task3';
import { isDecimalText, subtractMoney, toTwoDecimals } from '../../lib/decimal';
import {
  cleanDetails, detailPlan, fieldLabel, fitSelection, groupOf, missingInput, procedureForm, procedureGroups, subtypeLabel, visibleFields,
} from '../../lib/procedures';
import { teethForFlow, teethText, toothStep } from '../../lib/teeth';
import { emptyExtras, extrasProblem, followUpCalls, rootCanalSteps, type ImplantDraft, type TreatmentExtras } from '../../lib/treatmentDraft';
import { useLoad } from '../../lib/useLoad';
import { ErrorBanner } from '../Form';
import { DatePicker } from '../ui/DatePicker';
import { Icon } from '../ui/Icon';
import { CanalEditor } from './CanalEditor';
import { ToothChart } from './ToothChart';
import { TreatmentIcon } from './TreatmentIcons';
import { OrthoCaseForm } from './VisitExtras';
import { ImplantCostFields } from './ImplantCostFields';

/**
 * Adds one new work item to the current Visit (Owner decisions 2026-11-01 and 2026-11-13). The Doctor prepares the whole treatment first —
 * treatment type, then the teeth where the treatment is recorded on teeth (baby teeth for «أطفال», permanent teeth otherwise; fixed and
 * removable prosthetics on teeth only; cleaning and cosmetic procedures and Orthodontics have no tooth step at all), every
 * procedure-specific detail (catalog fields, canal working lengths and today's root canal steps, implant details, the required internal
 * material cost, installment months), price and discount — all in local state; nothing is saved until «إضافة العلاج إلى الزيارة», which
 * creates the work item and then saves the prepared values through their existing routes. The workspace shows only the current Visit's
 * work (no previous-case block).
 */
export function AddTreatmentPanel({ visit, onChanged, reload }: { visit: VisitDetail; onChanged: (v: VisitDetail) => void; reload: () => Promise<void> }) {
  const { data: catalog, error: catalogError } = useLoad<ProcedureType[]>('/api/doctor/procedure-types');
  const [groupKey, setGroupKey] = useState('');
  const [code, setCode] = useState('');
  const [teeth, setTeeth] = useState<string[]>([]);
  const [area, setArea] = useState('');
  const [values, setValues] = useState<Record<string, string>>({});
  const [extras, setExtras] = useState<TreatmentExtras>(emptyExtras);
  const [price, setPrice] = useState('');
  const [discount, setDiscount] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const groups = useMemo(() => procedureGroups
    .map((g) => ({ ...g, types: (catalog ?? []).filter((t) => groupOf(t.code).key === g.key) }))
    .filter((g) => g.types.length > 0), [catalog]);
  const group = groups.find((g) => g.key === groupKey);
  const type = catalog?.find((t) => t.code === code);
  const form = type ? procedureForm(type) : null;
  const plan = type ? detailPlan(type, values) : null;
  const pediatric = groupKey === 'pediatric';
  const tooth = toothStep(groupKey, type);

  // Only the steps this treatment has are shown and numbered: no empty «السن» step for a whole-mouth treatment or Orthodontics, no
  // details step for a procedure with nothing to fill, no price step for Orthodontics (its own terms).
  const showTooth = tooth.state !== 'no-tooth';
  const showDetails = !(plan && !plan.hasDetails);
  const showPrice = !form?.ortho;
  const toothNo = 2;
  const detailsNo = showTooth ? 3 : 2;
  const priceNo = detailsNo + (showDetails ? 1 : 0);

  function reset() {
    setGroupKey('');
    setCode('');
    setTeeth([]);
    setArea('');
    setValues({});
    setExtras(emptyExtras());
    setPrice('');
    setDiscount('');
    setError(null);
  }

  /** A new procedure starts with a clean draft of its own details; the tooth / area chosen is kept, trimmed to the procedure's rule. */
  function pickCode(next: string, chosen = teeth) {
    const t = catalog?.find((x) => x.code === next);
    setCode(next);
    setValues({});
    setExtras(emptyExtras());
    setError(null);
    if (t) {
      const fitted = fitSelection(t, chosen, area);
      setTeeth(fitted.teeth);
      setArea(fitted.area);
    }
  }

  /** The treatment is chosen first; entering or leaving «أطفال» switches the chart and drops teeth of the other dentition. */
  function pickGroup(key: string) {
    const g = groups.find((x) => x.key === key);
    const chosen = (key === 'pediatric') !== pediatric ? teethForFlow(teeth, key === 'pediatric') : teeth;
    setGroupKey(key);
    setTeeth(chosen);
    setError(null);
    if (g && g.types.length === 1) {
      pickCode(g.types[0]!.code, chosen);
    } else {
      setCode('');
      setValues({});
      setExtras(emptyExtras());
    }
  }

  /** Everything is checked before the first request, so «إضافة» does not stop half-way on a typing mistake or a missing cost. */
  function problem(): string | null {
    if (!type || !plan) {
      return 'اختر نوع العلاج.';
    }
    if (price.trim() && !isDecimalText(price)) {
      return 'السعر غير صحيح.';
    }
    if (discount.trim() && (!isDecimalText(discount) || !price.trim())) {
      return 'الخصم يحتاج سعرًا صحيحًا.';
    }
    return missingInput(type, teeth, values) ?? extrasProblem(plan, extras);
  }

  /** «إضافة العلاج إلى الزيارة»: create the work item, then its price, discount and the prepared details; the Visit refreshes once. */
  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    const blocking = problem();
    if (blocking || !type || !plan) {
      setError(blocking);
      return;
    }
    setBusy(true);
    try {
      let current = await api.post<VisitDetail>(`/api/doctor/visits/${visit.id}/treatments`,
        { procedureCode: type.code, teeth: teeth.length ? teeth : null, area: area || null, details: cleanDetails(type, values) });
      const added = current.treatments[current.treatments.length - 1]!;
      if (price.trim()) {
        current = await api.put<VisitDetail>(`/api/doctor/treatment-records/${added.recordId}/pricing`, { price: toTwoDecimals(price) });
        const line = current.treatments.find((t) => t.recordId === added.recordId)?.ownPricing;
        if (line && discount.trim() && toTwoDecimals(discount) !== '0.00') {
          await api.put<VisitDetail>(`/api/doctor/pricing-lines/${line.lineId}/discount`, { discount: toTwoDecimals(discount), expectedEntrySeq: line.entrySeq });
        }
      }
      for (const call of followUpCalls(plan, extras, visit.id, added.case.id)) {
        await (call.method === 'PUT' ? api.put(call.url, call.body) : api.post(call.url, call.body));
      }
      onChanged(await api.get<VisitDetail>(`/api/doctor/visits/${visit.id}`));
      reset();
    } catch (e) {
      setError(e);
      void reload();
    } finally {
      setBusy(false);
    }
  }

  const where = teeth.length ? teethText(teeth) : area;

  return (
    <section className="section add-treatment" aria-label="إضافة علاج">
      <header>
        <div>
          <h2>إضافة علاج</h2>
          <span className="sub">كل علاج حالة مستقلة؛ يمكن إضافة أكثر من علاج في الزيارة نفسها.</span>
        </div>
      </header>
      <form className="guided" onSubmit={(e) => void submit(e)} noValidate>
        <ErrorBanner error={catalogError} />

        <div className="guided-step" id="step-procedure">
          <h3>
            <span className="step-no">1</span> نوع العلاج
            {group && <span className="step-title-value">— {group.label}</span>}
          </h3>
          <div className="procedure-groups" role="group" aria-label="نوع العلاج">
            {groups.map((g) => (
              <button key={g.key} type="button" className={`group-card${groupKey === g.key ? ' selected' : ''}`} aria-pressed={groupKey === g.key}
                onClick={() => pickGroup(g.key)}>
                {groupKey === g.key && (
                  <span className="group-check" aria-hidden="true">
                    <Icon name="check" size={12} />
                  </span>
                )}
                <TreatmentIcon group={g.key} />
                <span>{g.label}</span>
              </button>
            ))}
          </div>
          {group && group.types.length > 1 && (
            <div className="subtype-picker">
              <span className="tooth-selection-label">{subtypeLabel(group.key)}</span>
              <div className="chips" role="group" aria-label={subtypeLabel(group.key)}>
                {group.types.map((t) => (
                  <button key={t.code} type="button" className={`chip${code === t.code ? ' selected' : ''}`} aria-pressed={code === t.code}
                    onClick={() => pickCode(t.code)}>
                    {t.name}
                  </button>
                ))}
              </div>
            </div>
          )}
          {groupKey === 'cleaning' && <p className="hint scope-note"><Icon name="info" size={15} /> يُسجَّل هذا العلاج على الفم كاملًا؛ لا حاجة لاختيار سن أو منطقة.</p>}
        </div>

        {showTooth && (
          <div className={`guided-step${tooth.state === 'chart' ? '' : ' muted-step'}`} id="step-tooth">
            <h3>
              <span className="step-no">{toothNo}</span> {tooth.state === 'chart' && !tooth.allowArea ? 'السن' : 'السن أو المنطقة'}
            </h3>
            {tooth.state === 'choose-treatment' && (
              <p className="step-placeholder">اختر نوع العلاج أولاً؛ يظهر بعده مخطط الأسنان المناسب — الأسنان الدائمة، أو الأسنان اللبنية لعلاج الأطفال.</p>
            )}
            {tooth.state === 'chart' && (
              <ToothChart dentition={tooth.dentition} mode={tooth.mode} teeth={teeth} onTeeth={setTeeth} allowArea={tooth.allowArea} area={area} onArea={setArea} />
            )}
          </div>
        )}

        {/* A procedure with nothing to fill (e.g. «أطفال» → Pulpotomy, or scaling) has no details block: the form goes straight to the price. */}
        {showDetails && (
          <div className={`guided-step${type ? '' : ' muted-step'}`} id="step-details">
            <h3>
              <span className="step-no">{detailsNo}</span> تفاصيل العلاج {type && <span className="step-title-value">— {type.name}</span>}
              {type && where && <span className="detail-where">{where}</span>}
            </h3>
            {!type && <p className="hint">تظهر تفاصيل العلاج هنا بمجرد اختيار نوع العلاج.</p>}
            {type && plan?.ortho && <OrthoCaseForm visitId={visit.id} onCreated={() => { reset(); void reload(); }} />}
            {type && plan?.fields.map((f) => (
              <OptionInput key={f.name} field={f} title={fieldLabel(type.code, f.name)} value={values[f.name] ?? ''}
                onChange={(v) => setValues((current) => withValue(type, current, f.name, v))} />
            ))}
            {plan?.rootCanal && <RootCanalDraft extras={extras} onChange={setExtras} />}
            {plan && (plan.implant || plan.labCost || plan.implantCosts || plan.installmentMonths) && (
              <div className="detail-grid">
                {plan.implant && <ImplantDraftFields implant={extras.implant} onChange={(implant) => setExtras({ ...extras, implant })} />}
                {plan.labCost && (
                  <label className="field cost-field">
                    <span>
                      {plan.costLabel} (ج.م) <span className="required-mark">مطلوبة</span>
                    </span>
                    <input inputMode="decimal" value={extras.labCost} onChange={(e) => setExtras({ ...extras, labCost: e.target.value })}
                      aria-required="true" placeholder="اكتب مصاريف المعمل" />
                    <span className="field-note">داخلية — لا تظهر للمريض؛ تظهر في «مصاريف المعمل». اكتب 0 إذا لم توجد تكلفة.</span>
                  </label>
                )}
                {plan.implantCosts && (
                  <ImplantCostFields costs={extras.implantCosts} onChange={(implantCosts) => setExtras({ ...extras, implantCosts })} />
                )}
                {plan.installmentMonths && (
                  <label className="field">
                    <span>شهور التقسيط (اختياري)</span>
                    <input type="number" min={1} max={120} value={extras.months} onChange={(e) => setExtras({ ...extras, months: e.target.value })} placeholder="بدون تقسيط" />
                  </label>
                )}
              </div>
            )}
          </div>
        )}

        {showPrice && (
          <div className={`guided-step${type ? '' : ' muted-step'}`} id="step-price">
            <h3>
              <span className="step-no">{priceNo}</span> السعر والخصم
            </h3>
            {!type && <p className="hint">يظهر السعر والخصم بعد اختيار نوع العلاج.</p>}
            {type && (
              <div className="inline wrap">
                <label className="field">
                  <span>السعر (ج.م)</span>
                  <input inputMode="decimal" value={price} onChange={(e) => setPrice(e.target.value)} placeholder="مثال: 1500" />
                </label>
                <label className="field">
                  <span>خصم ثابت (ج.م، اختياري)</span>
                  <input inputMode="decimal" value={discount} onChange={(e) => setDiscount(e.target.value)} placeholder="0" disabled={!price.trim()} />
                </label>
                {price.trim() && isDecimalText(price) && (!discount.trim() || isDecimalText(discount)) && (
                  <span className="total-preview">
                    الإجمالي للمريض: <strong>{totalText(price, discount)}</strong> ج.م
                  </span>
                )}
              </div>
            )}
            {type && <p className="hint">يمكن ترك السعر فارغاً لخطوة لا يُحاسَب عليها في هذه الزيارة. لا يُحفظ شيء قبل الضغط على «إضافة العلاج إلى الزيارة».</p>}
            <ErrorBanner error={error} />
            <div className="actions">
              <button type="submit" disabled={busy || !type}>
                إضافة العلاج إلى الزيارة
              </button>
              {type && (
                <button type="button" className="ghost" onClick={reset}>
                  إلغاء
                </button>
              )}
            </div>
          </div>
        )}
      </form>
    </section>
  );
}

/** Root canal, before it is added: canal working lengths and the steps done in this session. */
function RootCanalDraft({ extras, onChange }: { extras: TreatmentExtras; onChange: (extras: TreatmentExtras) => void }) {
  return (
    <>
      <CanalEditor rows={extras.canals} onRows={(canals) => onChange({ ...extras, canals })} />
      <div className="field">
        <span>خطوات تمت في هذه الجلسة (اختياري)</span>
        <div className="chips" role="group" aria-label="خطوات تمت في هذه الجلسة">
          {rootCanalSteps.map((step) => {
            const done = extras.steps.includes(step);
            return (
              <button key={step} type="button" className={`chip${done ? ' selected' : ''}`} aria-pressed={done}
                onClick={() => onChange({ ...extras, steps: done ? extras.steps.filter((s) => s !== step) : [...extras.steps, step] })}>
                {stepLabels[step] ?? step}
              </button>
            );
          })}
        </div>
      </div>
    </>
  );
}

/**
 * Implant, before it is added (Owner decision 2026-11-13): «زرعة عظم» (the bone graft flag), membrane, the procedure date from the
 * calendar and healing 1–6 months — cells of the same compact grid as the material cost. Optional now, completable on the card.
 */
function ImplantDraftFields({ implant, onChange }: { implant: ImplantDraft; onChange: (implant: ImplantDraft) => void }) {
  return (
    <>
      <div className="field">
        <span>إضافات الزراعة</span>
        <div className="toggle-row">
          <ToggleChip label="زرعة عظم" checked={implant.boneGraft} onChange={(boneGraft) => onChange({ ...implant, boneGraft })} />
          <ToggleChip label="غشاء" checked={implant.membrane} onChange={(membrane) => onChange({ ...implant, membrane })} />
        </div>
      </div>
      <div className="field">
        <span>تاريخ الإجراء</span>
        <DatePicker value={implant.procedureDate} onChange={(procedureDate) => onChange({ ...implant, procedureDate })} ariaLabel="تاريخ الإجراء" />
      </div>
      <label className="field">
        <span>مدة الالتئام (1–6 أشهر)</span>
        <input type="number" min={1} max={6} value={implant.healingMonths} onChange={(e) => onChange({ ...implant, healingMonths: e.target.value })} />
      </label>
    </>
  );
}

/** A yes / no option as one tappable chip with a visible check (keyboard: Space / Enter). */
export function ToggleChip({ label: text, checked, onChange }: { label: string; checked: boolean; onChange: (checked: boolean) => void }) {
  return (
    <button type="button" role="checkbox" aria-checked={checked} className={`chip toggle-chip${checked ? ' selected' : ''}`} onClick={() => onChange(!checked)}>
      <span className="toggle-box" aria-hidden="true">
        {checked && <Icon name="check" size={12} />}
      </span>
      {text}
    </button>
  );
}

/** Changing a field clears fields that are no longer allowed (e.g. the composite zone when GIC is chosen). */
function withValue(type: ProcedureType, current: Record<string, string>, name: string, value: string): Record<string, string> {
  const next = { ...current, [name]: value };
  const allowed = new Set(visibleFields(type, next).map((f) => f.name));
  return Object.fromEntries(Object.entries(next).filter(([k]) => allowed.has(k)));
}

function totalText(price: string, discount: string): string {
  return subtractMoney(toTwoDecimals(price), toTwoDecimals(discount.trim() || '0'));
}

/** Enum fields as one-tap choices; text fields as inputs (from the catalog definition). */
export function OptionInput({ field, value, onChange, title = null }: {
  field: OptionField;
  value: string;
  onChange: (v: string) => void;
  /** A procedure-specific label instead of the generic one (e.g. «اسم الإجراء» for «أطفال» → Other). */
  title?: string | null;
}) {
  const text = title ?? label(field.name);
  if (field.kind === 'enum') {
    return (
      <div className="field">
        <span>{text}</span>
        <div className="segmented wrap" role="radiogroup" aria-label={text}>
          {field.values?.map((v) => (
            <button key={v} type="button" role="radio" aria-checked={value === v} className={value === v ? 'active' : ''} onClick={() => onChange(value === v ? '' : v)}>
              {label(v)}
            </button>
          ))}
        </div>
      </div>
    );
  }
  return (
    <label className="field">
      <span>{text}</span>
      <input value={value} onChange={(e) => onChange(e.target.value)} required={field.required === true} />
    </label>
  );
}
