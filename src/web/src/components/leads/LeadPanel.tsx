import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../../api/client';
import { leadStatusLabels, type Lead, type LeadContact } from '../../api/crm';
import { useAuth } from '../../auth/AuthContext';
import {
  contactBody, contactOutcomeLabels, contactOutcomes, contactOutcomeTones, contactProblem, followUpBucket, followUpBucketLabels, hasLeadName,
  isContactOutcome, leadDisplayName, telLink, whatsAppLink, type ContactOutcome,
} from '../../lib/leads';
import { formatDisplayDate, shiftDays } from '../../lib/calendar';
import { clinicToday, formatClinicDateTime } from '../../lib/time';
import { useLoad } from '../../lib/useLoad';
import { ErrorBanner } from '../Form';
import { Badge } from '../ui';
import { DatePicker } from '../ui/DatePicker';
import { Icon } from '../ui/Icon';

/** The Lead's newest outcome as a coloured badge with its label (never colour alone). */
export function OutcomeBadge({ outcome }: { outcome: string | null }) {
  if (!isContactOutcome(outcome)) {
    return <Badge tone="neutral">لم يتم التواصل</Badge>;
  }
  return <Badge tone={contactOutcomeTones[outcome]}>{contactOutcomeLabels[outcome]}</Badge>;
}

/** «اليوم» / «متأخرة» / the date of the Lead's next follow-up. */
export function FollowUpChip({ date }: { date: string | null }) {
  const { me } = useAuth();
  const bucket = followUpBucket(date, clinicToday(me?.clinicTimezone));
  if (bucket === 'none') {
    return <span className="muted">—</span>;
  }
  return (
    <span className={`follow-chip ${bucket}`}>
      <Icon name="calendar" size={13} />
      {bucket === 'upcoming' ? formatDisplayDate(date) : `${followUpBucketLabels[bucket]} · ${formatDisplayDate(date)}`}
    </span>
  );
}

/** Call and WhatsApp in one tap (links only: nothing is sent by the system). */
export function ContactLinks({ phone, compact = false }: { phone: string | null; compact?: boolean }) {
  if (!phone) {
    return null;
  }
  return (
    <span className={`contact-links${compact ? ' compact' : ''}`}>
      <a className="contact-link call" href={telLink(phone)} aria-label={`اتصال ${phone}`} title="اتصال">
        <Icon name="phone" size={16} />
        {!compact && 'اتصال'}
      </a>
      <a className="contact-link whatsapp" href={whatsAppLink(phone)} target="_blank" rel="noreferrer" aria-label={`واتساب ${phone}`} title="واتساب">
        <Icon name="message" size={16} />
        {!compact && 'واتساب'}
      </a>
    </span>
  );
}

/**
 * Everything a Sales employee does with one Lead (Owner decision 2026-11-13), without leaving the list: add or correct the name,
 * call / WhatsApp, record what happened (one of the five outcomes, an optional short note, «هكلمه تاني يوم» with its date), see the
 * contact history and the real booking state. «مهتم وحجز» is offered only when the Lead's patient really has an appointment.
 */
export function LeadPanel({ lead, onChanged, showOpenLink = true }: { lead: Lead; onChanged: (lead: Lead) => void; showOpenLink?: boolean }) {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const today = clinicToday(zone);
  const contacts = useLoad<LeadContact[]>(`/api/sales/leads/${lead.id}/contacts`);
  const [outcome, setOutcome] = useState<ContactOutcome | null>(null);
  const [note, setNote] = useState('');
  const [callAgain, setCallAgain] = useState(false);
  const [followUp, setFollowUp] = useState(shiftDays(today, 1));
  const [problem, setProblem] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState<string | null>(null);

  useEffect(() => {
    setOutcome(null);
    setNote('');
    setCallAgain(false);
    setFollowUp(shiftDays(today, 1));
    setProblem(null);
    setError(null);
    setSaved(null);
  }, [lead.id, today]);

  async function record() {
    const date = callAgain ? followUp : null;
    const blocking = contactProblem(outcome, date, today, lead.booking !== null);
    setProblem(blocking);
    setError(null);
    if (blocking || !outcome) {
      return;
    }
    setBusy(true);
    try {
      const updated = await api.post<Lead>(`/api/sales/leads/${lead.id}/contacts`, contactBody(outcome, note, date));
      setSaved(`تم تسجيل «${contactOutcomeLabels[outcome]}»${updated.nextFollowUpDate ? ` — المتابعة يوم ${formatDisplayDate(updated.nextFollowUpDate)}` : ''}.`);
      setOutcome(null);
      setNote('');
      setCallAgain(false);
      onChanged(updated);
      void contacts.reload();
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="lead-panel">
      <header className="lead-panel-head">
        <LeadName lead={lead} onChanged={onChanged} />
        <div className="lead-phone">
          <span className="ltr phone-number">{lead.phone ?? '—'}</span>
          <ContactLinks phone={lead.phone} />
        </div>
        <div className="lead-facts">
          <OutcomeBadge outcome={lead.lastContactOutcome} />
          <Badge tone={lead.isOpen ? 'info' : 'neutral'}>{leadStatusLabels[lead.status]}</Badge>
          {lead.lastContactAt && <span className="muted">آخر تواصل: {formatClinicDateTime(lead.lastContactAt, zone)}</span>}
        </div>
        {lead.booking ? (
          <p className="lead-booking booked">
            <Icon name="calendarCheck" size={16} /> محجوز: {formatClinicDateTime(lead.booking.startAt, zone)} — {lead.booking.doctorName}
          </p>
        ) : lead.convertedPatientId ? (
          <p className="lead-booking">
            <Icon name="calendar" size={16} /> تم تحويله إلى مريض، ولا يوجد له موعد نشط.{' '}
            <Link to={`/appointments?patientId=${lead.convertedPatientId}`}>احجز موعداً</Link>
          </p>
        ) : null}
      </header>

      {lead.isOpen || lead.convertedPatientId ? (
        <section className="lead-contact" aria-label="تسجيل تواصل">
          <h3>ماذا حدث في التواصل؟</h3>
          <div className="outcome-buttons" role="radiogroup" aria-label="نتيجة التواصل">
            {contactOutcomes.map((o) => {
              const disabled = o === 'InterestedBooked' && !lead.booking;
              return (
                <button key={o} type="button" role="radio" aria-checked={outcome === o} disabled={disabled}
                  className={`outcome-button tone-${contactOutcomeTones[o]}${outcome === o ? ' selected' : ''}`}
                  title={disabled ? 'يتطلب موعداً محجوزاً فعلاً للعميل' : undefined}
                  onClick={() => {
                    setOutcome(o);
                    setProblem(null);
                    if (o === 'NotInterested') {
                      setCallAgain(false);
                    }
                  }}>
                  {outcome === o && <Icon name="check" size={14} />}
                  {contactOutcomeLabels[o]}
                </button>
              );
            })}
          </div>
          <label className="field">
            <span>ملاحظة قصيرة (اختياري)</span>
            <input value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)} placeholder="مثال: يفضّل الاتصال بعد الخامسة" />
          </label>
          {outcome !== 'NotInterested' && (
            <div className="call-again">
              <button type="button" role="checkbox" aria-checked={callAgain} className={`chip toggle-chip${callAgain ? ' selected' : ''}`}
                onClick={() => setCallAgain(!callAgain)}>
                <span className="toggle-box" aria-hidden="true">{callAgain && <Icon name="check" size={12} />}</span>
                هكلمه تاني يوم
              </button>
              {callAgain && (
                <>
                  <DatePicker value={followUp} onChange={setFollowUp} min={today} clearable={false} ariaLabel="موعد المتابعة" />
                  <span className="quick-dates">
                    {[1, 2, 7].map((d) => (
                      <button key={d} type="button" className="link" onClick={() => setFollowUp(shiftDays(today, d))}>
                        {d === 1 ? 'غداً' : d === 2 ? 'بعد يومين' : 'بعد أسبوع'}
                      </button>
                    ))}
                  </span>
                </>
              )}
            </div>
          )}
          {problem && (
            <div className="error" role="alert">
              {problem}
            </div>
          )}
          <ErrorBanner error={error} />
          {saved && (
            <div className="ok" role="status">
              {saved}
            </div>
          )}
          <div className="actions">
            <button type="button" disabled={busy || !outcome} onClick={() => void record()}>
              {busy ? 'جارٍ الحفظ…' : 'حفظ التواصل'}
            </button>
            {showOpenLink && !lead.convertedPatientId && (
              <Link className="button secondary" to={`/leads/${lead.id}`}>
                تحويل إلى مريض وحجز
              </Link>
            )}
          </div>
        </section>
      ) : (
        <p className="hint">هذا العميل مغلق (غير مهتم).</p>
      )}

      <section className="lead-history" aria-label="سجل التواصل">
        <h3>سجل التواصل</h3>
        <ErrorBanner error={contacts.error} />
        {contacts.data && contacts.data.length === 0 && <p className="hint">لم يُسجَّل أي تواصل بعد.</p>}
        <ol>
          {contacts.data?.map((c) => (
            <li key={c.id}>
              <OutcomeBadge outcome={c.outcome} />
              <span className="muted">{formatClinicDateTime(c.attemptedAt, zone)}</span>
              {c.nextFollowUpDate && <span className="muted">· متابعة {formatDisplayDate(c.nextFollowUpDate)}</span>}
              {c.notes && <p>{c.notes}</p>}
            </li>
          ))}
        </ol>
      </section>
    </div>
  );
}

/** The Lead's name, added or corrected in place; only the name changes (phone, owner, status and conversion are untouched). */
function LeadName({ lead, onChanged }: { lead: Lead; onChanged: (lead: Lead) => void }) {
  const [editing, setEditing] = useState(false);
  const [name, setName] = useState(lead.name ?? '');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    setName(lead.name ?? '');
    setEditing(false);
  }, [lead.id, lead.name]);

  async function save() {
    if (!name.trim()) {
      return;
    }
    setBusy(true);
    setError(null);
    try {
      onChanged(await api.put<Lead>(`/api/sales/leads/${lead.id}/name`, { name: name.trim() }, lead.version));
      setEditing(false);
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  }

  if (!editing) {
    return (
      <div className="lead-name">
        <h2 className={hasLeadName(lead) ? '' : 'unnamed'}>{leadDisplayName(lead)}</h2>
        <button type="button" className="link" onClick={() => setEditing(true)}>
          <Icon name="edit" size={14} /> {hasLeadName(lead) ? 'تعديل الاسم' : 'إضافة الاسم'}
        </button>
      </div>
    );
  }

  return (
    <form className="lead-name editing" onSubmit={(e) => { e.preventDefault(); void save(); }}>
      <input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} placeholder="اسم العميل" aria-label="اسم العميل" autoFocus />
      <button type="submit" disabled={busy || !name.trim()}>
        حفظ
      </button>
      <button type="button" className="ghost" onClick={() => { setEditing(false); setName(lead.name ?? ''); }}>
        إلغاء
      </button>
      <ErrorBanner error={error} />
    </form>
  );
}
