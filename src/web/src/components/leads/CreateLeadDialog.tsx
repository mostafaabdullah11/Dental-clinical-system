import { useEffect, useState, type FormEvent } from 'react';
import { api } from '../../api/client';
import type { Lead } from '../../api/crm';
import { duplicateNote, emptyNewLead, newLeadBody, newLeadProblems, phoneDigits, type NewLeadForm } from '../../lib/leads';
import { Dialog } from '../Dialog';
import { ErrorBanner, Field } from '../Form';
import { SalesEmployeePicker } from '../SalesEmployeePicker';
import { Icon } from '../ui/Icon';

/**
 * «إضافة عميل محتمل» (Owner decision 2026-11-27) — one compact dialog for Sales / Reception and the Manager. The phone is required and the
 * name optional (a phone-only Lead is valid, never given an invented name); source, requested service, notes and the next follow-up date
 * are optional and folded away. Sales / Reception: the Lead becomes the employee's own (the server decides; no owner is sent). Manager:
 * names the responsible Sales employee, as before. While typing the phone, the same yes / no duplicate check as the Moderator intake is
 * shown — informational only, saving is never blocked. Creating a Lead creates no patient, appointment or commission.
 */
export function CreateLeadDialog({ manager, onClose, onCreated }: { manager: boolean; onClose: () => void; onCreated: (lead: Lead) => void }) {
  const [form, setForm] = useState<NewLeadForm>(emptyNewLead);
  const [more, setMore] = useState(false);
  const [problems, setProblems] = useState<ReturnType<typeof newLeadProblems>>({});
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [duplicate, setDuplicate] = useState<{ patientExists: boolean; leadExists: boolean } | null>(null);
  const set = (key: keyof NewLeadForm) => (value: string) => {
    setForm((f) => ({ ...f, [key]: value }));
    setProblems((p) => ({ ...p, [key]: undefined }));
  };

  useEffect(() => {
    setDuplicate(null);
    if (phoneDigits(form.phone).length < 6) {
      return;
    }
    const timer = window.setTimeout(() => {
      api.post<{ patientExists: boolean; leadExists: boolean }>('/api/sales/leads/phone-check', { phone: form.phone.trim() })
        .then(setDuplicate, () => setDuplicate(null));
    }, 400);
    return () => window.clearTimeout(timer);
  }, [form.phone]);

  async function submit(event: FormEvent) {
    event.preventDefault();
    const found = newLeadProblems(form, manager);
    setProblems(found);
    if (Object.keys(found).length > 0 || busy) {
      return;
    }
    setBusy(true);
    setError(null);
    try {
      onCreated(await api.post<Lead>('/api/sales/leads', newLeadBody(form, manager)));
    } catch (e) {
      setError(e);
      setBusy(false);
    }
  }

  const note = duplicateNote(duplicate);
  return (
    <Dialog labelledBy="new-lead-title" onClose={() => !busy && onClose()} className="lead-create-dialog" onSubmit={(e) => void submit(e)}>
      <h2 id="new-lead-title">
        <Icon name="userPlus" size={20} /> إضافة عميل محتمل
      </h2>
      <p className="hint">
        {manager ? 'يُسجَّل باسم موظف المبيعات الذي تختاره ويظهر عنده فوراً.' : 'يُسجَّل باسمك ويظهر في «عملائي المحتملون» تحت تاريخ اليوم.'}
      </p>
      <ErrorBanner error={error} />
      <Field label="رقم الهاتف *" field="phone" error={error}>
        <input value={form.phone} onChange={(e) => set('phone')(e.target.value)} inputMode="tel" autoComplete="off" className="ltr" data-autofocus
          aria-required="true" aria-invalid={problems.phone ? true : undefined} placeholder="01xxxxxxxxx" maxLength={32} />
        {problems.phone && <small className="field-error">{problems.phone}</small>}
        {note && <small className="duplicate-note" role="status">{note}</small>}
      </Field>
      <Field label="الاسم (اختياري)" field="name" error={error}>
        <input value={form.name} onChange={(e) => set('name')(e.target.value)} maxLength={200} placeholder="يمكن تركه فارغاً وإضافته لاحقاً" />
        {problems.name && <small className="field-error">{problems.name}</small>}
      </Field>
      {manager && (
        <Field label="موظف المبيعات المسؤول * (يصبح أيضاً الموظف الأصلي)" field="salesEmployeeId" error={error}>
          <SalesEmployeePicker value={form.owner} onChange={set('owner')} />
          {problems.owner && <small className="field-error">{problems.owner}</small>}
        </Field>
      )}
      <button type="button" className="link lead-more-toggle" aria-expanded={more} onClick={() => setMore(!more)}>
        <Icon name="chevronDown" size={16} /> بيانات إضافية (اختياري)
      </button>
      {more && (
        <div className="lead-more">
          <Field label="المصدر" field="source" error={error}>
            <input value={form.source} onChange={(e) => set('source')(e.target.value)} maxLength={100} placeholder="فيسبوك، واتساب، ترشيح…" />
          </Field>
          <Field label="الخدمة المطلوبة" field="interestedService" error={error}>
            <input value={form.interestedService} onChange={(e) => set('interestedService')(e.target.value)} maxLength={200} />
          </Field>
          <Field label="موعد المتابعة التالي" field="nextFollowUpDate" error={error}>
            <input type="date" value={form.nextFollowUpDate} onChange={(e) => set('nextFollowUpDate')(e.target.value)} />
          </Field>
          <Field label="ملاحظات" field="notes" error={error}>
            <textarea value={form.notes} onChange={(e) => set('notes')(e.target.value)} maxLength={2000} rows={2} />
          </Field>
        </div>
      )}
      <div className="actions">
        <button type="submit" disabled={busy}>
          {busy ? 'جارٍ الحفظ…' : 'حفظ العميل المحتمل'}
        </button>
        <button type="button" className="secondary" onClick={onClose} disabled={busy}>
          إلغاء
        </button>
      </div>
    </Dialog>
  );
}
