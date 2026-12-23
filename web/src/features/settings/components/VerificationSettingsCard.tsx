import React, { useEffect } from 'react';
import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { Field } from '../../../components/Field';
import {
  useUpdateVerificationSettings,
  useVerificationSettings,
} from '../hooks/useVerificationSettings';
import { describeError } from '../lib/describeError';
import {
  verificationSettingsSchema,
  type VerificationSettingsForm,
} from '../lib/verificationSettingsSchema';

/** P14 (SPECS §16): who verifies tradies, and the related time limits. Audited. */
export const VerificationSettingsCard: React.FC = () => {
  const { data, isLoading, isError } = useVerificationSettings();
  const update = useUpdateVerificationSettings();

  const {
    register,
    handleSubmit,
    reset,
    formState: { errors, isDirty },
  } = useForm<VerificationSettingsForm>({ resolver: zodResolver(verificationSettingsSchema) });

  useEffect(() => {
    if (data) reset(data);
  }, [data, reset]);

  const onSubmit = (values: VerificationSettingsForm) =>
    update.mutate(values, { onSuccess: (saved) => reset(saved) });

  return (
    <section className="card" aria-labelledby="verification-settings-title">
      <div className="card-head">
        <h2 id="verification-settings-title">Verification</h2>
      </div>
      <div className="card-body stack">
        {isLoading && (
          <p className="muted" role="status" aria-busy="true">
            Loading verification settings…
          </p>
        )}
        {isError && <Banner variant="error">Could not load verification settings.</Banner>}
        {update.isSuccess && !isDirty && (
          <Banner variant="success">Verification settings saved and audited.</Banner>
        )}
        {update.isError && (
          <Banner variant="error">
            Failed to save verification settings. {describeError(update.error)}
          </Banner>
        )}

        {data && (
          <form onSubmit={handleSubmit(onSubmit)} className="stack" noValidate>
            <Banner variant="error">
              Community verification is only partly built. With staff checks off, declared
              credentials count at once, and the homeowner check and reports are not available yet.
            </Banner>

            <label className="choice">
              <input type="checkbox" role="switch" className="switch" {...register('adminEnabled')} />
              <span className="stack" style={{ gap: 'var(--sp-1)' }}>
                <span className="t-title">Staff verify credentials</span>
                <span className="t-meta c-soft">
                  When off, tradies declare credentials and homeowners check them.
                </span>
              </span>
            </label>

            <div className="grid c2">
              <Field label="Days to dispute a warning" error={errors.disputeWindowDays?.message}>
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    {...register('disputeWindowDays', { valueAsNumber: true })}
                  />
                )}
              </Field>
              <Field
                label="Hours between check reminders"
                error={errors.checkReminderHours?.message}
              >
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    {...register('checkReminderHours', { valueAsNumber: true })}
                  />
                )}
              </Field>
            </div>

            <div className="row">
              <Button type="submit" kind="accent" disabled={!isDirty} loading={update.isPending}>
                {update.isPending ? 'Saving…' : 'Save verification settings'}
              </Button>
            </div>
          </form>
        )}
      </div>
    </section>
  );
};
