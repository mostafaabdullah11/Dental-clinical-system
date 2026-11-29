import { useState, type FormEvent } from 'react';
import { useAuth } from '../auth/AuthContext';
import { Logo } from '../components/brand/Logo';
import { ErrorBanner, Field } from '../components/Form';
import { Icon } from '../components/ui/Icon';

/**
 * Sign-in (owner decision 2026-11-03): one login card beside the clinic's brand panel — no development shortcuts, no feature list.
 * The card comes first in the document (and first on a phone); on a wide screen the brand panel sits on the right.
 * Signing in is AuthContext.login, unchanged: the same two fields, the same request, the same Arabic error message.
 */
export function LoginPage() {
  const { login } = useAuth();
  const [userName, setUserName] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await login(userName, password);
    } catch (e) {
      setError(e);
      setPassword('');
    } finally {
      setBusy(false);
    }
  }

  return (
    <main className="login-page">
      <div className="login-panel">
        <form className="card login-card" onSubmit={(e) => void submit(e)}>
          <header className="login-card-head">
            <h1>تسجيل الدخول</h1>
            <p className="login-intro">أدخل اسم المستخدم وكلمة المرور للمتابعة.</p>
          </header>
          <ErrorBanner error={error} />
          <Field label="اسم المستخدم" field="userName" error={error}>
            <span className="input-icon">
              <Icon name="user" size={19} />
              <input className="ltr" value={userName} onChange={(e) => setUserName(e.target.value)} autoComplete="username" required />
            </span>
          </Field>
          <Field label="كلمة المرور" field="password" error={error}>
            <span className="input-icon">
              <Icon name="lock" size={19} />
              <input className="ltr" type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="current-password" required />
            </span>
          </Field>
          <button type="submit" disabled={busy}>
            {busy ? (
              <>
                <span className="spinner" aria-hidden="true" /> جارٍ الدخول…
              </>
            ) : (
              <>
                دخول <Icon name="login" size={19} />
              </>
            )}
          </button>
          <p className="login-help">
            <Icon name="help" size={17} />
            <span>
              <strong>نسيت كلمة المرور؟</strong> يرجى التواصل مع مدير العيادة لتعيين كلمة مرور جديدة.
            </span>
          </p>
        </form>
      </div>

      <section className="login-brand">
        <BrandArt />
        <div className="login-brand-body">
          <Logo className="login-logo" label="Dawood Dental Clinic" />
          <p className="login-brand-name">عيادة داوود للأسنان</p>
          <p className="login-brand-line">رعاية متخصصة لطب وجراحة الأسنان</p>
        </div>
      </section>
    </main>
  );
}

/** The brand panel's quiet dental art (decorative, inline SVG — no image files): a large tooth outline, soft waves, a tooth and a mirror. */
function BrandArt() {
  return (
    <>
      <svg className="login-art-outline" viewBox="0 0 220 240" aria-hidden="true" focusable="false">
        <path
          d="M52 34C72 12 104 18 110 30C116 18 148 12 168 34C194 62 186 108 170 140C158 166 160 214 142 224C126 232 120 186 110 166C100 186 94 232 78 224C60 214 62 166 50 140C34 108 26 62 52 34Z"
          fill="none"
          stroke="#ffffff"
          strokeWidth="12"
          strokeLinejoin="round"
        />
      </svg>
      <svg className="login-art-waves" viewBox="0 0 800 260" preserveAspectRatio="none" aria-hidden="true" focusable="false">
        <defs>
          <linearGradient id="login-wave-back" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0" stopColor="#96bede" stopOpacity="0.45" />
            <stop offset="1" stopColor="#c3dbee" stopOpacity="0.15" />
          </linearGradient>
          <linearGradient id="login-wave-front" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0" stopColor="#ffffff" stopOpacity="0.9" />
            <stop offset="1" stopColor="#ffffff" stopOpacity="0.35" />
          </linearGradient>
        </defs>
        <path d="M0 118C170 48 340 196 540 120C660 74 740 66 800 74V260H0Z" fill="url(#login-wave-back)" />
        <path d="M0 176C190 104 410 246 610 168C700 134 760 128 800 132V260H0Z" fill="url(#login-wave-front)" />
      </svg>
      <svg className="login-art-figure" viewBox="0 0 380 300" aria-hidden="true" focusable="false">
        <defs>
          <linearGradient id="login-tooth" x1="0" y1="0" x2="1" y2="0.35">
            <stop offset="0" stopColor="#ffffff" />
            <stop offset="0.45" stopColor="#f5f8fb" />
            <stop offset="1" stopColor="#cddbe8" />
          </linearGradient>
          <linearGradient id="login-tooth-shade" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0" stopColor="#ffffff" stopOpacity="0" />
            <stop offset="1" stopColor="#b9cde0" stopOpacity="0.55" />
          </linearGradient>
          <linearGradient id="login-metal" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0" stopColor="#f3f6f9" />
            <stop offset="0.45" stopColor="#b3c0cd" />
            <stop offset="1" stopColor="#e2e8ee" />
          </linearGradient>
          <linearGradient id="login-rim" x1="0" y1="0" x2="1" y2="1">
            <stop offset="0" stopColor="#f6f8fa" />
            <stop offset="0.5" stopColor="#9fb0c1" />
            <stop offset="1" stopColor="#dde4eb" />
          </linearGradient>
          <linearGradient id="login-glass" x1="0.1" y1="0" x2="0.9" y2="1">
            <stop offset="0" stopColor="#f4f9fd" />
            <stop offset="0.5" stopColor="#c9dcec" />
            <stop offset="1" stopColor="#9db9d3" />
          </linearGradient>
          <radialGradient id="login-shadow" cx="0.5" cy="0.5" r="0.5">
            <stop offset="0" stopColor="#5f87ad" stopOpacity="0.26" />
            <stop offset="1" stopColor="#5f87ad" stopOpacity="0" />
          </radialGradient>
        </defs>
        <ellipse cx="250" cy="276" rx="140" ry="14" fill="url(#login-shadow)" />
        <g transform="translate(176 78) scale(0.84)">
          <path
            d="M52 34C72 12 104 18 110 30C116 18 148 12 168 34C194 62 186 108 170 140C158 166 160 214 142 224C126 232 120 186 110 166C100 186 94 232 78 224C60 214 62 166 50 140C34 108 26 62 52 34Z"
            fill="url(#login-tooth)"
            stroke="#d3dfeb"
            strokeWidth="1.5"
          />
          <path
            d="M50 140C62 166 60 214 78 224C94 232 100 186 110 166C120 186 126 232 142 224C160 214 158 166 170 140C150 152 70 152 50 140Z"
            fill="url(#login-tooth-shade)"
          />
          <path d="M62 46C76 30 96 32 104 44" fill="none" stroke="#ffffff" strokeWidth="6" strokeLinecap="round" />
        </g>
        <g transform="rotate(24 112 214)">
          <rect x="146" y="211" width="84" height="6" rx="3" fill="url(#login-metal)" />
          <rect x="226" y="206" width="148" height="16" rx="8" fill="url(#login-metal)" />
          <path
            d="M244 208v12M253 208v12M262 208v12M271 208v12M280 208v12M289 208v12M298 208v12M307 208v12M316 208v12M325 208v12M334 208v12M343 208v12M352 208v12"
            stroke="#7d8fa3"
            strokeOpacity="0.32"
            strokeWidth="1.1"
          />
          <ellipse cx="112" cy="214" rx="38" ry="33" fill="url(#login-rim)" />
          <ellipse cx="112" cy="214" rx="33" ry="28.5" fill="url(#login-glass)" />
          <path d="M88 204C94 192 108 187 122 189" fill="none" stroke="#ffffff" strokeWidth="4" strokeLinecap="round" opacity="0.8" />
        </g>
      </svg>
    </>
  );
}
