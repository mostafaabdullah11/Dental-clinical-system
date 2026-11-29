import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../../api/client';
import type { Prescription, VisitDetail } from '../../api/task3';
import { isLocalCode } from '../../lib/prescriptions';
import { useLoad } from '../../lib/useLoad';
import { ErrorBanner } from '../Form';
import { Badge } from '../ui';
import { PrescriptionBuilder } from './PrescriptionBuilder';

/** FR-RX-001..004: prescriptions of this Visit; editable while the Visit is open, then only the own Doctor's correction. */
export function PrescriptionPanel({ visit, startCreating = false, onChanged }: { visit: VisitDetail; startCreating?: boolean; onChanged?: () => void }) {
  const { data, error, reload } = useLoad<Prescription[]>(`/api/doctor/patients/${visit.patient.id}/prescriptions`);
  const mine = (data ?? []).filter((p) => p.visitId === visit.id);
  const [creating, setCreating] = useState(startCreating);
  const changed = () => {
    void reload();
    onChanged?.();
  };

  return (
    <div className="rx-panel">
      <ErrorBanner error={error} />
      {mine.map((p) => (
        <PrescriptionView key={p.id} prescription={p} visit={visit} onChanged={changed} />
      ))}
      {visit.canEdit && !creating && (
        <button type="button" className="secondary" onClick={() => setCreating(true)}>
          {mine.length ? 'روشتة العلاج (إضافية)' : 'كتابة روشتة العلاج'}
        </button>
      )}
      {creating && (
        <PrescriptionBuilder
          onSave={async (body) => {
            await api.post(`/api/doctor/visits/${visit.id}/prescriptions`, body);
            setCreating(false);
            changed();
          }}
          onCancel={() => setCreating(false)}
        />
      )}
    </div>
  );
}

function PrescriptionView({ prescription: p, visit, onChanged }: { prescription: Prescription; visit: VisitDetail; onChanged: () => void }) {
  const [mode, setMode] = useState<'view' | 'edit' | 'correct'>('view');
  const canEdit = visit.canEdit && p.isOwn;
  const canCorrect = p.visitFinalized && p.isOwn;

  if (mode === 'edit') {
    return (
      <PrescriptionBuilder
        initial={p}
        onSave={async (body) => {
          await api.put(`/api/doctor/prescriptions/${p.id}`, body, p.version);
          setMode('view');
          onChanged();
        }}
        onCancel={() => setMode('view')}
      />
    );
  }

  if (mode === 'correct') {
    return (
      <PrescriptionBuilder
        initial={p}
        withReason
        onSave={async (body) => {
          await api.post(`/api/doctor/prescriptions/${p.id}/corrections`, body);
          setMode('view');
          onChanged();
        }}
        onCancel={() => setMode('view')}
      />
    );
  }

  return (
    <div className="subsection">
      <ol>
        {p.items.map((i) => (
          <li key={i.id}>
            <strong>{i.medicationName}</strong> {i.isCustom && <Badge tone="warning">مخصص</Badge>}{isLocalCode(i.catalogCode) && <Badge tone="info">مضاف محلياً</Badge>} {[i.dosage, i.frequency, i.duration].filter(Boolean).join(' — ')}
            {i.instructions && <div className="hint">{i.instructions}</div>}
          </li>
        ))}
      </ol>
      {p.generalNotes && <p className="hint">{p.generalNotes}</p>}
      <div className="actions">
        <Link to={`/prescriptions/${p.id}/print`} target="_blank" rel="noreferrer">
          طباعة
        </Link>
        {canEdit && (
          <button type="button" className="link" onClick={() => setMode('edit')}>
            تعديل
          </button>
        )}
        {canCorrect && (
          <button type="button" className="link" onClick={() => setMode('correct')}>
            تصحيح (بعد إنهاء الزيارة)
          </button>
        )}
      </div>
    </div>
  );
}
