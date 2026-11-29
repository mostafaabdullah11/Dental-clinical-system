import { formatMoney } from '../../lib/decimal';
import { implantCostKeys, implantCostLabels, implantCostTotal, type ImplantCostDraft } from '../../lib/treatmentDraft';

/**
 * «مصاريف زراعة» (Owner decision 2026-11-27): exactly three required inputs named «Crown», «Abutment», «Screw» (English names inside the
 * Arabic RTL screen) and the read-only «إجمالي مصاريف الزراعة» computed exactly (no floating point) as soon as all three are valid. Blank is
 * never zero; 0 is typed when there is no cost. One row on desktop, stacked on a phone. Internal: never shown to the patient; the server
 * recomputes the total and stores it as the case's cost.
 */
export function ImplantCostFields({ costs, onChange, disabled = false }: {
  costs: ImplantCostDraft;
  onChange: (costs: ImplantCostDraft) => void;
  disabled?: boolean;
}) {
  const total = implantCostTotal(costs);
  return (
    <fieldset className="implant-costs" disabled={disabled}>
      <legend>
        مصاريف زراعة <span className="required-mark">مطلوبة</span>
      </legend>
      <div className="implant-costs-grid">
        {implantCostKeys.map((key) => (
          <label key={key} className="field cost-field">
            <span>
              <bdi>{implantCostLabels[key]}</bdi> (ج.م)
            </span>
            <input inputMode="decimal" value={costs[key]} aria-required="true" aria-label={`${implantCostLabels[key]} (ج.م)`} placeholder="0.00"
              name={`implant-${key}`} onChange={(e) => onChange({ ...costs, [key]: e.target.value })} />
          </label>
        ))}
        <div className="field implant-costs-total" aria-live="polite">
          <span>إجمالي مصاريف الزراعة</span>
          <output>{total === null ? '—' : `${formatMoney(total)} ج.م`}</output>
        </div>
      </div>
      <span className="field-note">داخلية — لا تظهر للمريض. الثلاثة مطلوبة؛ اكتب 0 لما لا تكلفة له.</span>
    </fieldset>
  );
}
