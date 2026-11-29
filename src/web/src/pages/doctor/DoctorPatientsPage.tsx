import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../../api/client';
import { visitStatusLabels, type DoctorRecentPatient } from '../../api/task3';
import type { PagedResult, PatientListItem } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { ErrorBanner } from '../../components/Form';
import { Badge, EmptyState, Loading, PageHeader, Section } from '../../components/ui';
import { formatAge } from '../../lib/patients';
import { formatClinicDateTime } from '../../lib/time';

const PAGE = 10;

/**
 * The Doctor's Patients page (Owner decision 2026-11-01): search by code or name on top, then «آخر المرضى» — the patients this Doctor
 * saw most recently (10 at a time, «عرض المزيد» appends the next page). Every row is Doctor-safe: identity, age, the last Visit and
 * its procedures; no contact, CRM, Original Sales or finance data exists in either response.
 */
export function DoctorPatientsPage() {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const [query, setQuery] = useState('');
  const [results, setResults] = useState<PagedResult<PatientListItem> | null>(null);
  const [searchError, setSearchError] = useState<unknown>(null);
  const [recent, setRecent] = useState<DoctorRecentPatient[]>([]);
  const [total, setTotal] = useState<number | null>(null);
  const [page, setPage] = useState(0);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<unknown>(null);

  const loadPage = useCallback(async (next: number) => {
    setLoading(true);
    setError(null);
    try {
      const result = await api.get<PagedResult<DoctorRecentPatient>>(`/api/doctor/patients/recent?page=${next}&pageSize=${PAGE}`);
      setRecent((current) => (next === 1 ? result.items : [...current, ...result.items]));
      setTotal(result.totalCount);
      setPage(next);
    } catch (e) {
      setError(e);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadPage(1);
  }, [loadPage]);

  async function search(event: FormEvent) {
    event.preventDefault();
    setSearchError(null);
    if (!query.trim()) {
      setResults(null);
      return;
    }
    try {
      setResults(await api.post<PagedResult<PatientListItem>>('/api/doctor/patients/search', { query: query.trim(), page: 1, pageSize: 25 }));
    } catch (e) {
      setSearchError(e);
    }
  }

  return (
    <>
      <PageHeader title="المرضى" lead="ابحث بكود المريض أو الاسم، أو افتح ملفاً من آخر مرضاك." />
      <form className="search-bar" role="search" onSubmit={(e) => void search(e)}>
        <input value={query} onChange={(e) => setQuery(e.target.value)} placeholder="كود المريض أو الاسم" aria-label="كود المريض أو الاسم" autoComplete="off" />
        <button type="submit">بحث</button>
        {results && (
          <button type="button" className="ghost" onClick={() => { setResults(null); setQuery(''); }}>
            مسح
          </button>
        )}
      </form>
      <ErrorBanner error={searchError} />

      {results && (
        <Section title="نتائج البحث" sub={`${results.totalCount} نتيجة`}>
          {results.items.length === 0 ? (
            <EmptyState title="لا توجد نتائج مطابقة" hint="جرّب جزءاً آخر من الاسم أو الكود." icon="users" />
          ) : (
            <ul className="patient-list">
              {results.items.map((p) => (
                <li key={p.id} className="patient-row">
                  <div className="patient-row-main">
                    <strong>{p.fullName}</strong>
                    <span className="muted">
                      {p.patientCode} · {formatAge(p.ageDisplay)}
                    </span>
                  </div>
                  <Link className="button secondary" to={`/patients/${p.id}`}>
                    فتح الملف
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </Section>
      )}

      <Section title="آخر المرضى" sub={total === null ? undefined : `${recent.length} من ${total}`}>
        <ErrorBanner error={error} />
        {total === 0 && <EmptyState title="لا يوجد مرضى بعد" hint="سيظهر هنا كل مريض تفتح له زيارة." icon="users" brand />}
        {recent.length > 0 && (
          <ul className="patient-list">
            {recent.map((p) => (
              <li key={p.id} className="patient-row">
                <div className="patient-row-main">
                  <strong>{p.fullName}</strong>
                  <span className="muted">
                    {p.patientCode} · {formatAge(p.ageDisplay)} · {p.visitCount} زيارة
                  </span>
                </div>
                <div className="patient-row-last">
                  <span>
                    آخر زيارة: {formatClinicDateTime(p.lastVisitAt, zone)}{' '}
                    <Badge tone={p.lastVisitStatus === 'Finalized' ? 'neutral' : 'warning'}>{visitStatusLabels[p.lastVisitStatus]}</Badge>
                  </span>
                  <span className="hint">{p.lastTreatments.length ? p.lastTreatments.join('، ') : 'كشف بدون علاج مسجّل'}</span>
                </div>
                <Link className="button secondary" to={`/patients/${p.id}`}>
                  فتح الملف
                </Link>
              </li>
            ))}
          </ul>
        )}
        {loading && <Loading />}
        {total !== null && recent.length < total && !loading && (
          <div className="load-more">
            <button type="button" className="secondary" onClick={() => void loadPage(page + 1)}>
              عرض المزيد
            </button>
          </div>
        )}
      </Section>
    </>
  );
}
