import React, { useCallback, useEffect, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useNavigate, useSearchParams } from 'react-router-dom';
import axios from 'axios';
import { Lock, Mail } from 'lucide-react';
import api from '../../services/api';
import { useAppName } from '../branding/hooks/useBrandConfig';
import { BrandMark } from '../branding/components/BrandMark';
import { BrandWordmark } from '../branding/components/BrandWordmark';
import { Banner } from '../../components/Banner';
import { Button } from '../../components/Button';
import { Field } from '../../components/Field';
import { CodeStep } from './CodeStep';
import { markActivity } from './lib/idle';
import { UNREACHABLE_MESSAGE } from '../../utils/messages';

// ─── Types ────────────────────────────────────────────────────────────────────

interface LoginFormValues {
  email: string;
  password: string;
}

// ─── Component ────────────────────────────────────────────────────────────────
export const AdminLogin: React.FC = () => {
  const { register, handleSubmit, formState: { errors } } = useForm<LoginFormValues>();
  const [error, setError] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(false);
  const [showPassword, setShowPassword] = useState(false);
  const [capsLock, setCapsLock] = useState(false);
  // Set once the password is accepted and a code has been emailed.
  const [codeStep, setCodeStep] = useState<(LoginFormValues & { challenge: string }) | null>(null);
  const navigate = useNavigate();
  const signedOutIdle = useSearchParams()[0].get('reason') === 'idle';
  const appName = useAppName();

  // The login screen is public, so the tab title can't rely on a session — but
  // the brand name comes from the same public config endpoint.
  useEffect(() => {
    document.title = `${appName} Admin Portal`;
  }, [appName]);

  // ── Shared post-auth handler ───────────────────────────────────────────────
  const handleAuthSuccess = useCallback(
    () => {
      markActivity(); // a new session, whatever an earlier one left behind
      navigate('/dashboard');
    },
    [navigate],
  );

  // ── Email/password submit ──────────────────────────────────────────────────
  const onSubmit = async (data: LoginFormValues) => {
    setIsLoading(true);
    setError(null);
    try {
      const res = await api.post<{ challenge: string }>('/auth/admin-login', {
        email: data.email,
        password: data.password,
      });
      setCodeStep({ ...data, challenge: res.data.challenge });
    } catch (err: unknown) {
      if (axios.isAxiosError<{ message?: string }>(err)) {
        if (err.response) {
          setError(err.response.data?.message ?? 'Failed to login');
        } else if (err.request) {
          setError(UNREACHABLE_MESSAGE);
        } else {
          setError('Failed to login');
        }
      } else {
        setError('Failed to login');
      }
    } finally {
      setIsLoading(false);
    }
  };

  // ── Render ─────────────────────────────────────────────────────────────────
  // Kit sign-in layout (frame `login`): brand aside from 1024 px up, form card always.
  return (
    <div className="auth">
      <aside className="hero auth-aside">
        <span className="brand-lockup">
          <BrandMark />
          <BrandWordmark className="wordmark-lg" />
        </span>
        <div className="stack">
          <p className="t-display">Marketplace operations, in one place.</p>
          <p className="t-body c-onHeroSoft">
            Verify tradies, review bank payments and settle disputes.
          </p>
        </div>
        <p className="t-meta c-onHeroSoft">Staff access only.</p>
      </aside>

      <main className="auth-main">
        <div className="auth-card">
          {/* The aside is hidden below 1024 px; keep the brand on the card there. */}
          <span className="brand-lockup auth-card-brand">
            <BrandMark />
            <BrandWordmark className="wordmark-lg" />
          </span>
          <h1 className="t-h1">Sign in</h1>
          <p className="t-body c-soft">
            {codeStep
              ? `Enter the 6-digit code we emailed to ${codeStep.email}.`
              : 'Use your staff account to continue.'}
          </p>

          {signedOutIdle && !error && !codeStep && (
            <Banner variant="info">
              You were signed out after 15 minutes without activity. Sign in again.
            </Banner>
          )}

          {error && (
            <Banner variant="error" title="Sign-in failed">
              {error}
            </Banner>
          )}

          {codeStep ? (
            <CodeStep
              email={codeStep.email}
              challenge={codeStep.challenge}
              onVerified={handleAuthSuccess}
              onResend={() => onSubmit(codeStep)}
              onBack={() => {
                setCodeStep(null);
                setError(null);
              }}
            />
          ) : (
          <form onSubmit={handleSubmit(onSubmit)} noValidate>
            <Field label="Email Address" error={errors.email?.message}>
              {(control) => (
                <span className="input-icon">
                  <Mail size={20} aria-hidden="true" />
                  <input
                    {...control}
                    type="email"
                    autoFocus
                    autoComplete="email"
                    {...register('email', { required: 'Email is required' })}
                    className="field"
                    placeholder="admin@example.com"
                  />
                </span>
              )}
            </Field>

            <Field label="Password" error={errors.password?.message}>
              {(control) => (
                <>
                  <span className="input-icon">
                    <Lock size={20} aria-hidden="true" />
                    <input
                      {...control}
                      aria-describedby={
                        [control['aria-describedby'], capsLock ? 'caps-lock-hint' : null]
                          .filter(Boolean)
                          .join(' ') || undefined
                      }
                      type={showPassword ? 'text' : 'password'}
                      autoComplete="current-password"
                      {...register('password', { required: 'Password is required' })}
                      onKeyUp={(e) => setCapsLock(e.getModifierState('CapsLock'))}
                      onBlur={() => setCapsLock(false)}
                      className="field has-trailing"
                      placeholder="••••••••"
                    />
                    <Button
                      kind="ghost"
                      size="sm"
                      className="input-trailing"
                      aria-controls={control.id}
                      aria-pressed={showPassword}
                      onClick={() => setShowPassword((v) => !v)}
                    >
                      {showPassword ? 'Hide' : 'Show'}
                    </Button>
                  </span>
                  {capsLock && (
                    <div id="caps-lock-hint" className="help" role="status">
                      Caps Lock is on.
                    </div>
                  )}
                </>
              )}
            </Field>

            <Button type="submit" kind="accent" size="lg" block loading={isLoading}>
              {isLoading ? 'Signing in…' : 'Sign in'}
            </Button>
          </form>
          )}
        </div>
      </main>
    </div>
  );
};
