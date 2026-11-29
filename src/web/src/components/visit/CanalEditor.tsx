import { addCanal, canAddCanal, canalLabel, MAX_CANALS, removeCanal, setLength, type CanalRow } from '../../lib/canals';

/**
 * «قياسات القنوات» (Owner decisions 2026-11-01): canals numbered قناة 1 … قناة 5, each with its working length in mm — no anatomical
 * names, no final file size. Presentational: the add-treatment form keeps the rows as a draft until «إضافة العلاج إلى الزيارة»; the
 * treatment card saves them with its own button. A saved canal stays as history (its length can change, it is not removed).
 */
export function CanalEditor({ rows, onRows, editable = true }: { rows: CanalRow[]; onRows: (rows: CanalRow[]) => void; editable?: boolean }) {
  return (
    <section className="canals" aria-label="قياسات القنوات">
      <header>
        <h4>قياسات القنوات</h4>
        <span className="hint">قياس العمل بالمليمتر — حتى {MAX_CANALS} قنوات</span>
      </header>
      {rows.length === 0 && <p className="hint">{editable ? 'لم تُسجَّل قنوات بعد. ابدأ بـ «إضافة قناة».' : 'لم تُسجَّل قياسات.'}</p>}
      {rows.length > 0 && (
        <ol className="canal-list">
          {rows.map((r) => (
            <li key={r.canalNumber} className={r.saved ? 'saved' : ''}>
              <span className="canal-name">{canalLabel(r.canalNumber)}</span>
              {editable ? (
                <label className="canal-length">
                  <input inputMode="decimal" value={r.lengthMm} placeholder="20.0" aria-label={`قياس العمل (مم) — ${canalLabel(r.canalNumber)}`}
                    onChange={(e) => onRows(setLength(rows, r.canalNumber, e.target.value))} />
                  <span className="unit">مم</span>
                </label>
              ) : (
                <span className="canal-value">{r.lengthMm} مم</span>
              )}
              {editable && !r.saved && (
                <button type="button" className="icon-button" aria-label={`إزالة ${canalLabel(r.canalNumber)}`} onClick={() => onRows(removeCanal(rows, r.canalNumber))}>
                  ×
                </button>
              )}
              {editable && r.saved && <span className="hint canal-saved">مسجّلة</span>}
            </li>
          ))}
        </ol>
      )}
      {editable && (
        <div className="canal-actions">
          <button type="button" className="secondary" disabled={!canAddCanal(rows)} onClick={() => onRows(addCanal(rows))}>
            + إضافة قناة
          </button>
        </div>
      )}
    </section>
  );
}
