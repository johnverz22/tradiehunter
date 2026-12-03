import React, { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Lock, Mail } from 'lucide-react';
import api from '../../../services/api';
import { useAppName } from '../../branding/hooks/useBrandConfig';
import { BrandMark } from '../../branding/components/BrandMark';
import { BrandWordmark } from '../../branding/components/BrandWordmark';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { Field } from '../../../components/Field';
import {
  MIN_PASSWORD_LENGTH,
  activationErrorMessage,
  activationRequest,
  hasErrors,
  validateActivation,
  type ActivationErrors,
  type ActivationValues,
} from '../lib/staffActivate';

/**
 * Public page the staff invite email links to: `/staff/activate?token=…`.
 * The invitee confirms their email and chooses a password (`POST /admin/staff/set-password`),
 * then signs in as usual. No session is created here.
 */
export const StaffActivate: React.FC = () => {
  const [params] = useSearchParams();
  const token = params.get('token') ?? '';
  const appName = useAppName();

  const [values, setValues] = useState<ActivationValues>({ email: '', password: '', confirm: '' });
  const [errors, setErrors] = useState<ActivationErrors>({});
  const [error, setError] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(false);
  const [done, setDone] = useState(false);

  useEffect(() => {
    document.title = `Activate your account · ${appName} Admin Portal`;
  }, [appName]);

  const set = (key: keyof ActivationValues) => (e: React.ChangeEvent<HTMLInputElement>) =>
    setValues((v) => ({ ...v, [key]: e.target.value }));

  const onSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isLoading) return;
    setError(null);
    const found = validateActivation(values);
    setErrors(found);
    if (hasErrors(found)) return;

    setIsLoading(true);
    try {
      await api.post('/admin/staff/set-password', activationRequest(values, token));
      setDone(true);
    } catch (err: unknown) {
      setError(activationErrorMessage(err));
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <div className="auth">
      <aside className="hero auth-aside">
        <span className="brand-lockup">
          <BrandMark />
          <BrandWordmark className="wordmark-lg" />
        </span>
        <div className="stack">
          <p className="t-display">Welcome to the team.</p>
          <p className="t-body c-onHeroSoft">
            Choose a password to activate your staff account.
          </p>
        </div>
        <p className="t-meta c-onHeroSoft">Staff access only.</p>
      </aside>

      <main className="auth-main">
        <div className="auth-card">
          <span className="brand-lockup auth-card-brand">
            <BrandMark />
            <BrandWordmark className="wordmark-lg" />
          </span>

          {done ? (
            <>
              <h1 className="t-h1">Account activated</h1>
              <Banner variant="success" title="You're all set">
                Your password is saved. Sign in with your email and new password.
              </Banner>
              <Link to="/login" className="btn btn-accent btn-lg btn-block">
                Go to sign in
              </Link>
            </>
          ) : (
            <>
              <h1 className="t-h1">Activate your account</h1>
              <p className="t-body c-soft">
                Confirm the email your invite was sent to and choose a password.
              </p>

              {!token && (
                <Banner variant="error" title="Invite link incomplete">
                  This link has no activation token. Open the link in your invite email again.
                </Banner>
              )}
              {error && (
                <Banner variant="error" title="Could not activate">
                  {error}
                </Banner>
              )}

              <form onSubmit={onSubmit} noValidate>
                <Field label="Email Address" error={errors.email}>
                  {(control) => (
                    <span className="input-icon">
                      <Mail size={20} aria-hidden="true" />
                      <input
                        {...control}
                        type="email"
                        autoFocus
                        autoComplete="email"
                        value={values.email}
                        onChange={set('email')}
                        className="field"
                        placeholder="you@example.com"
                      />
                    </span>
                  )}
                </Field>

                <Field
                  label="New password"
                  help={`At least ${MIN_PASSWORD_LENGTH} characters, with upper and lower case, a number and a symbol.`}
                  error={errors.password}
                >
                  {(control) => (
                    <span className="input-icon">
                      <Lock size={20} aria-hidden="true" />
                      <input
                        {...control}
                        type="password"
                        autoComplete="new-password"
                        value={values.password}
                        onChange={set('password')}
                        className="field"
                      />
                    </span>
                  )}
                </Field>

                <Field label="Confirm password" error={errors.confirm}>
                  {(control) => (
                    <span className="input-icon">
                      <Lock size={20} aria-hidden="true" />
                      <input
                        {...control}
                        type="password"
                        autoComplete="new-password"
                        value={values.confirm}
                        onChange={set('confirm')}
                        className="field"
                      />
                    </span>
                  )}
                </Field>

                <Button type="submit" kind="accent" size="lg" block loading={isLoading} disabled={!token}>
                  {isLoading ? 'Activating…' : 'Activate account'}
                </Button>
              </form>
            </>
          )}
        </div>
      </main>
    </div>
  );
};
