import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../api/client';
import type { PagedResult, PatientListItem, SalesRecentPatient } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner } from '../components/Form';
import { Icon } from '../components/ui/Icon';
import { AppointmentStatusBadge, Badge, EmptyState, Loading, PageHeader, Section } from '../components/ui';
import { moneyCompare } from '../api/task4';
import { formatAge } from '../lib/patients';
import { RECENT_PAGE_SIZE, appendPage, hasMore, listMode } from '../lib/salesPatients';
import { formatClinicDateTime } from '../lib/time';

/**
 * Sales / Reception «المرضى» (Owner decision 2026-11-01): search by code, name or phone on top; with no active search the page shows
 * «آخر المرضى» — the most recently registered patients, 10 at a time with «عرض المزيد». Rows carry operational data only (phone, age,
 * last visit, next appointment, outstanding balance) from a Sales-only endpoint; nothing clinical exists in either response. Sales /
 * Reception registers new patients from here (Owner correction 2026-11-05). Owner decision 2026-11-21: the Manager uses this same page;
 * the Manager's search reads the Manager's own search route (same result shape), everything else the same shared routes.
 */
export function SalesPatientsPage() {
  const { me, can } = useAuth();
  const zone = me?.clinicTimezone;
  const [query, setQuery] = useState('');
  const [results, setResults] = useState<PagedResult<PatientListItem> | null>(null);
  const [searchError, setSearchError] = useState<unknown>(null);
  const [recent, setRecent] = useState<SalesRecentPatient[]>([]);
  const [total, setTotal] = useState<number | null>(null);
  const [page, setPage] = useState(0);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<unknown>(null);

  const loadPage = useCallback(async (next: number) => {
    setLoading(true);
    setError(null);
    try {
      const result = await api.get<PagedResult<SalesRecentPatient>>(`/api/sales/patients/recent?page=${next}&pageSize=${RECENT_PAGE_SIZE}`);
      setRecent((current) => appendPage(current, result));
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
      const url = me?.role === 'MANAGER' ? '/api/manager/patients/search' : '/api/sales/patients/search';
      setResults(await api.post<PagedResult<PatientListItem>>(url, { query: query.trim(), page: 1, pageSize: 25 }));
    } catch (e) {
      setSearchError(e);
    }
  }

  /** Clearing the box returns to «آخر المرضى» at once (no reload). */
  function type(value: string) {
    setQuery(value);
    if (!value.trim()) {
      setResults(null);
      setSearchError(null);
    }
  }

  const mode = listMode(query, results !== null);

  return (
    <>
      <PageHeader
        title="المرضى"
        lead="ابحث بالكود أو الاسم أو رقم الهاتف، أو افتح ملفاً من آخر المرضى المسجلين."
        actions={can('Patients.Register') ? (
          <Link className="button" to="/patients/new">
            <Icon name="userPlus" size={16} /> تسجيل مريض جديد
          </Link>
        ) : undefined}
      />
      <form className="search-bar" role="search" onSubmit={(e) => void search(e)}>
        <input type="search" value={query} onChange={(e) => type(e.target.value)} placeholder="كود المريض أو الاسم أو رقم الهاتف"
          aria-label="كود المريض أو الاسم أو رقم الهاتف" autoComplete="off" />
        <button type="submit">بحث</button>
        {results && (
          <button type="button" className="ghost" onClick={() => type('')}>
            مسح
          </button>
        )}
      </form>
      <ErrorBanner error={searchError} />

      {mode === 'search' && results && (
        <Section title="نتائج البحث" sub={`${results.totalCount} نتيجة`}>
          {results.items.length === 0 ? (
            <EmptyState title="لا توجد نتائج مطابقة" hint="جرّب جزءاً آخر من الاسم أو الكود أو أول أرقام الهاتف." icon="users" />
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
                  <div className="patient-row-contact">{p.phone ? <span className="ltr">{p.phone}</span> : <span className="hint">بدون هاتف</span>}</div>
                  <Link className="button secondary" to={`/patients/${p.id}`}>
                    فتح الملف
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </Section>
      )}

      {mode === 'recent' && (
        <Section title="آخر المرضى" sub={total === null ? undefined : `${recent.length} من ${total}`}>
          <ErrorBanner error={error} />
          {total === 0 && <EmptyState title="لا يوجد مرضى بعد" hint="سجّل أول مريض من «تسجيل مريض جديد»." icon="users" brand />}
          {recent.length > 0 && (
            <ul className="patient-list">
              {recent.map((p) => (
                <li key={p.id} className="patient-row sales-row">
                  <div className="patient-row-main">
                    <strong>{p.fullName}</strong>
                    <span className="muted">
                      {p.patientCode} · {formatAge(p.ageDisplay)}
                    </span>
                  </div>
                  <div className="patient-row-contact">
                    {p.phone ? <span className="ltr">{p.phone}</span> : <span className="hint">بدون هاتف</span>}
                    <span className="hint">سُجّل {formatClinicDateTime(p.registeredAt, zone)}</span>
                  </div>
                  <div className="patient-row-last">
                    <span>
                      <span className="hint">آخر زيارة: </span>
                      {p.lastVisitAt ? formatClinicDateTime(p.lastVisitAt, zone) : 'لا توجد'}
                    </span>
                    <span>
                      <span className="hint">الموعد القادم: </span>
                      {p.nextAppointment ? (
                        <>
                          {formatClinicDateTime(p.nextAppointment.startAt, zone)} — {p.nextAppointment.doctorName}{' '}
                          <AppointmentStatusBadge status={p.nextAppointment.status} />
                        </>
                      ) : (
                        'لا يوجد'
                      )}
                    </span>
                  </div>
                  <div className="patient-row-money">
                    {moneyCompare(p.outstanding, '0.00') > 0 ? <Badge tone="warning">متبقٍ {p.outstanding} ج.م</Badge> : <Badge tone="success">لا مستحقات</Badge>}
                  </div>
                  <Link className="button secondary" to={`/patients/${p.id}`}>
                    فتح الملف
                  </Link>
                </li>
              ))}
            </ul>
          )}
          {loading && <Loading />}
          {hasMore(recent.length, total) && !loading && (
            <div className="load-more">
              <button type="button" className="secondary" onClick={() => void loadPage(page + 1)}>
                عرض المزيد
              </button>
            </div>
          )}
        </Section>
      )}
    </>
  );
}
