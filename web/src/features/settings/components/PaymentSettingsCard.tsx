import React, { useEffect } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { Field } from '../../../components/Field';
import { usePaymentSettings, useUpdatePaymentSettings } from '../hooks/usePaymentSettings';
import { describeError } from '../lib/describeError';
import {
  paymentSettingsSchema,
  WEEKDAYS,
  type PaymentSettingsForm,
} from '../lib/paymentSettingsSchema';
import type { PaymentSettings } from '../../../services/adminApi';

const toForm = (s: PaymentSettings): PaymentSettingsForm => ({
  ...s,
  periodDay: s.periodDay as PaymentSettingsForm['periodDay'],
  accountName: s.accountName ?? '',
  accountNumber: s.accountNumber ?? '',
  referenceFormat: s.referenceFormat ?? '',
});

/** P13 (SPECS §15): payment mode and platform fee settings. Staff and Superadmin, audited. */
export const PaymentSettingsCard: React.FC = () => {
  const { data, isLoading, isError } = usePaymentSettings();
  const update = useUpdatePaymentSettings();

  const {
    register,
    handleSubmit,
    reset,
    control,
    formState: { errors, isDirty },
  } = useForm<PaymentSettingsForm>({ resolver: zodResolver(paymentSettingsSchema) });

  useEffect(() => {
    if (data) reset(toForm(data));
  }, [data, reset]);

  const mode = useWatch({ control, name: 'mode' });

  const onSubmit = (values: PaymentSettingsForm) =>
    update.mutate(values, { onSuccess: (saved) => reset(toForm(saved)) });

  return (
    <section className="card" aria-labelledby="payment-settings-title">
      <div className="card-head">
        <h2 id="payment-settings-title">Payments</h2>
      </div>
      <div className="card-body stack">
        {isLoading && (
          <p className="muted" role="status" aria-busy="true">
            Loading payment settings…
          </p>
        )}
        {isError && <Banner variant="error">Could not load payment settings.</Banner>}
        {update.isSuccess && !isDirty && (
          <Banner variant="success">Payment settings saved and audited.</Banner>
        )}
        {update.isError && (
          <Banner variant="error">
            Failed to save payment settings. {describeError(update.error)}
          </Banner>
        )}

        {data && (
          <form onSubmit={handleSubmit(onSubmit)} className="stack" noValidate>
            <Field
              label="Payment mode"
              error={errors.mode?.message}
              help="Applies to jobs posted after saving. Existing jobs keep their mode."
            >
              {(a11y) => (
                <span className="select-wrap">
                  <select {...a11y} className="select" {...register('mode')}>
                    <option value="Platform">Platform (homeowner pays TradieHunter)</option>
                    <option value="Direct">Direct (homeowner pays the tradie)</option>
                  </select>
                </span>
              )}
            </Field>
            {mode === 'Direct' ? (
              <Banner variant="info">
                Direct mode: homeowners pay tradies directly and the platform collects the fees below
                on weekly statements. Fee settings are hidden while Platform mode is on.
              </Banner>
            ) : (
              <p className="t-meta muted">
                Fee settings apply only while Direct payment mode is on.
              </p>
            )}

            {mode === 'Direct' && (
              <>
                <label className="choice">
                  <input type="checkbox" role="switch" className="switch" {...register('trialActive')} />
                  <span className="stack" style={{ gap: 'var(--sp-1)' }}>
                    <span className="t-title">Free period</span>
                    <span className="t-meta c-soft">No fees for jobs posted while this is on.</span>
                  </span>
                </label>

                <div className="grid c2">
                  <Field label="Homeowner fee (%)" error={errors.homeownerPercent?.message}>
                    {(a11y) => (
                      <input
                        {...a11y}
                        className="field"
                        type="number"
                        step="0.01"
                        {...register('homeownerPercent', { valueAsNumber: true })}
                      />
                    )}
                  </Field>
                  <Field label="Tradie fee (%)" error={errors.tradiePercent?.message}>
                    {(a11y) => (
                      <input
                        {...a11y}
                        className="field"
                        type="number"
                        step="0.01"
                        {...register('tradiePercent', { valueAsNumber: true })}
                      />
                    )}
                  </Field>
                  <Field label="Statement closes on" error={errors.periodDay?.message}>
                    {(a11y) => (
                      <span className="select-wrap">
                        <select {...a11y} className="select" {...register('periodDay')}>
                          {WEEKDAYS.map((d) => (
                            <option key={d} value={d}>
                              {d}
                            </option>
                          ))}
                        </select>
                      </span>
                    )}
                  </Field>
                  <Field label="Days to pay a statement" error={errors.dueDays?.message}>
                    {(a11y) => (
                      <input
                        {...a11y}
                        className="field"
                        type="number"
                        {...register('dueDays', { valueAsNumber: true })}
                      />
                    )}
                  </Field>
                  <Field
                    label="Auto-confirm receipts after (hours)"
                    error={errors.autoConfirmHours?.message}
                  >
                    {(a11y) => (
                      <input
                        {...a11y}
                        className="field"
                        type="number"
                        {...register('autoConfirmHours', { valueAsNumber: true })}
                      />
                    )}
                  </Field>
                  <Field label="Fee account name" optional error={errors.accountName?.message}>
                    {(a11y) => <input {...a11y} className="field" {...register('accountName')} />}
                  </Field>
                  <Field label="Fee account number" optional error={errors.accountNumber?.message}>
                    {(a11y) => <input {...a11y} className="field" {...register('accountNumber')} />}
                  </Field>
                  <Field
                    label="Payment reference format"
                    optional
                    error={errors.referenceFormat?.message}
                    help="You can use {TradieCode} and {PeriodEnd}."
                  >
                    {(a11y) => <input {...a11y} className="field" {...register('referenceFormat')} />}
                  </Field>
                </div>
              </>
            )}

            <div className="row">
              <Button type="submit" kind="accent" disabled={!isDirty} loading={update.isPending}>
                {update.isPending ? 'Saving…' : 'Save payment settings'}
              </Button>
            </div>
          </form>
        )}
      </div>
    </section>
  );
};
