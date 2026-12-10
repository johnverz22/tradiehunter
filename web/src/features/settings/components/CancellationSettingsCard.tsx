import React, { useEffect, useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { Field } from '../../../components/Field';
import { DescriptionList, InfoRow } from '../../../components/DescriptionList';
import {
  useCancellationSettings,
  useUpdateCancellationSettings,
} from '../hooks/useCancellationSettings';
import type { CancellationSettings } from '../../../services/adminApi';

const DEFAULTS: CancellationSettings = {
  graceMinutes: 30,
  freeBeforeStartHours: 24,
  bookedFeePercent: 10,
  bookedFeeMin: 20,
  bookedFeeMax: 100,
  minBillableHours: 1,
  hoursRounding: 0.25,
  capPercentOfEstimate: 100,
  tradieSharePercent: 80,
  waivedReasonCodes: '',
};

const schema = z
  .object({
    graceMinutes: z.number({ invalid_type_error: 'Required' }).int().min(0).max(1440),
    freeBeforeStartHours: z.number({ invalid_type_error: 'Required' }).int().min(0).max(72),
    bookedFeePercent: z.number({ invalid_type_error: 'Required' }).min(0).max(100),
    bookedFeeMin: z.number({ invalid_type_error: 'Required' }).min(0),
    bookedFeeMax: z.number({ invalid_type_error: 'Required' }).min(0),
    minBillableHours: z.number({ invalid_type_error: 'Required' }).min(0).max(24),
    hoursRounding: z.number({ invalid_type_error: 'Required' }).min(0.01).max(1),
    capPercentOfEstimate: z.number({ invalid_type_error: 'Required' }).min(1).max(200),
    tradieSharePercent: z.number({ invalid_type_error: 'Required' }).min(0).max(100),
    waivedReasonCodes: z.string().nullable().optional(),
  })
  .refine((v) => v.bookedFeeMax >= v.bookedFeeMin, {
    message: 'Max fee must be >= min fee',
    path: ['bookedFeeMax'],
  });

type FormValues = z.infer<typeof schema>;

const round2 = (n: number) => Math.round((n + Number.EPSILON) * 100) / 100;

/**
 * P4 (§5): Cancellation policy settings + live preview calculator.
 * Editable by Staff and Superadmin. Changes are audited and stamped onto
 * newly-booked v2 jobs so in-flight bookings keep their terms.
 */
export const CancellationSettingsCard: React.FC = () => {
  const { data, isLoading, isError } = useCancellationSettings();
  const update = useUpdateCancellationSettings();

  const {
    register,
    handleSubmit,
    reset,
    watch,
    formState: { errors, isDirty },
  } = useForm<FormValues>({ resolver: zodResolver(schema), defaultValues: data });

  useEffect(() => {
    if (data) reset({ ...data, waivedReasonCodes: data.waivedReasonCodes ?? '' });
  }, [data, reset]);

  const current = watch();

  // Live preview calculator state
  const [previewStatus, setPreviewStatus] = useState<'Booked' | 'InProgress'>('Booked');
  const [previewEstimate, setPreviewEstimate] = useState<number>(400);
  const [previewHourlyRate, setPreviewHourlyRate] = useState<number>(100);
  const [previewHoursWorked, setPreviewHoursWorked] = useState<number>(1.1);
  const [previewHoursToStart, setPreviewHoursToStart] = useState<number>(4);
  const [previewMinsSinceBooked, setPreviewMinsSinceBooked] = useState<number>(45);

  const preview = useMemo(() => {
    const p = { ...DEFAULTS, ...current };
    const est = Math.max(0, previewEstimate || 0);
    if (est <= 0) {
      return { fee: 0, tradie: 0, platform: 0, note: 'No estimate — fee is $0 (staff alerted).' };
    }
    if (previewStatus === 'Booked') {
      if (previewMinsSinceBooked <= (p.graceMinutes ?? 30)) {
        return { fee: 0, tradie: 0, platform: 0, note: `Within ${p.graceMinutes}-min grace window.` };
      }
      if (previewHoursToStart > (p.freeBeforeStartHours ?? 24)) {
        return {
          fee: 0,
          tradie: 0,
          platform: 0,
          note: `More than ${p.freeBeforeStartHours} h before scheduled start.`,
        };
      }
      const raw = round2(est * ((p.bookedFeePercent ?? 10) / 100));
      const maxCap = Math.min(p.bookedFeeMax ?? 100, est);
      const fee = Math.max(p.bookedFeeMin ?? 20, Math.min(maxCap, raw));
      const tradie = round2(fee * ((p.tradieSharePercent ?? 80) / 100));
      return { fee, tradie, platform: round2(fee - tradie), note: 'Booked cancellation fee.' };
    }

    // InProgress
    const interval = p.hoursRounding > 0 ? p.hoursRounding : 0.25;
    const roundedH = Math.ceil(Math.max(0, previewHoursWorked) / interval) * interval;
    const billableH = Math.max(roundedH, p.minBillableHours ?? 1);
    const labour = round2(billableH * Math.max(0, previewHourlyRate));
    const bookedRaw = round2(est * ((p.bookedFeePercent ?? 10) / 100));
    const bookedFee = Math.max(
      p.bookedFeeMin ?? 20,
      Math.min(Math.min(p.bookedFeeMax ?? 100, est), bookedRaw),
    );
    const cap = round2(est * ((p.capPercentOfEstimate ?? 100) / 100));
    const fee = Math.min(round2(labour + bookedFee), cap);
    const tradie = round2(fee * ((p.tradieSharePercent ?? 80) / 100));
    return {
      fee,
      tradie,
      platform: round2(fee - tradie),
      note: `${billableH} h billable + $${bookedFee.toFixed(2)} booked fee (capped at $${cap.toFixed(2)}).`,
    };
  }, [
    current,
    previewStatus,
    previewEstimate,
    previewHourlyRate,
    previewHoursWorked,
    previewHoursToStart,
    previewMinsSinceBooked,
  ]);

  const onSubmit = async (values: FormValues) => {
    const payload: CancellationSettings = {
      ...values,
      waivedReasonCodes: values.waivedReasonCodes?.trim() || null,
    };
    await update.mutateAsync(payload);
    reset({ ...payload, waivedReasonCodes: payload.waivedReasonCodes ?? '' });
  };

  const handleResetDefaults = () => {
    reset(DEFAULTS, { keepDefaultValues: true });
  };

  return (
    <section className="card" aria-labelledby="cancellation-settings-title">
      <div className="card-head">
        <h2 id="cancellation-settings-title">Cancellation policy (v2)</h2>
      </div>
      <div className="card-body stack">
        {isLoading && (
          <p className="muted" role="status" aria-busy="true">
            Loading cancellation policy…
          </p>
        )}
        {isError && <Banner variant="error">Could not load cancellation policy.</Banner>}
        {update.isSuccess && !isDirty && (
          <Banner variant="success">Cancellation policy saved and audited.</Banner>
        )}
        {update.isError && (
          <Banner variant="error">Failed to save cancellation policy. Check your values.</Banner>
        )}

        {data && (
          <form onSubmit={handleSubmit(onSubmit)} className="stack" noValidate>
            <div className="grid c2">
              <Field
                label="Grace window (minutes)"
                error={errors.graceMinutes?.message}
                help="Free cancellation window immediately after booking."
              >
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    {...register('graceMinutes', { valueAsNumber: true })}
                  />
                )}
              </Field>
              <Field
                label="Free before start (hours)"
                error={errors.freeBeforeStartHours?.message}
                help="Free when cancelled more than this many hours before scheduled start."
              >
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    {...register('freeBeforeStartHours', { valueAsNumber: true })}
                  />
                )}
              </Field>
              <Field label="Booked fee (%)" error={errors.bookedFeePercent?.message}>
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    step="0.5"
                    {...register('bookedFeePercent', { valueAsNumber: true })}
                  />
                )}
              </Field>
              <Field label="Booked fee min ($)" error={errors.bookedFeeMin?.message}>
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    step="1"
                    {...register('bookedFeeMin', { valueAsNumber: true })}
                  />
                )}
              </Field>
              <Field label="Booked fee max ($)" error={errors.bookedFeeMax?.message}>
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    step="1"
                    {...register('bookedFeeMax', { valueAsNumber: true })}
                  />
                )}
              </Field>
              <Field label="In-progress min billable hours" error={errors.minBillableHours?.message}>
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    step="0.25"
                    {...register('minBillableHours', { valueAsNumber: true })}
                  />
                )}
              </Field>
              <Field label="Hours rounding increment" error={errors.hoursRounding?.message}>
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    step="0.05"
                    {...register('hoursRounding', { valueAsNumber: true })}
                  />
                )}
              </Field>
              <Field label="In-progress cap (% of estimate)" error={errors.capPercentOfEstimate?.message}>
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    step="1"
                    {...register('capPercentOfEstimate', { valueAsNumber: true })}
                  />
                )}
              </Field>
              <Field
                label="Tradie share (%)"
                error={errors.tradieSharePercent?.message}
                help="Remaining % goes to the platform."
              >
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    step="1"
                    {...register('tradieSharePercent', { valueAsNumber: true })}
                  />
                )}
              </Field>
              <Field
                label="Extra waived reason codes"
                error={errors.waivedReasonCodes?.message}
                help="Comma-separated reason codes to waive in addition to built-in waivers."
              >
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    placeholder="e.g. homeowner_issue"
                    {...register('waivedReasonCodes')}
                  />
                )}
              </Field>
            </div>

            <div className="row" style={{ gap: 'var(--sp-3)' }}>
              <Button type="submit" kind="accent" disabled={!isDirty} loading={update.isPending}>
                {update.isPending ? 'Saving…' : 'Save cancellation policy'}
              </Button>
              <Button type="button" kind="ghost" onClick={handleResetDefaults}>
                Reset to defaults
              </Button>
            </div>
          </form>
        )}

        {/* Live preview calculator */}
        <div className="card" style={{ background: 'var(--bg-subtle)' }}>
          <div className="card-head">
            <h3>Live preview calculator</h3>
          </div>
          <div className="card-body stack">
            <div className="grid c2">
              <Field label="Job status">
                {(a11y) => (
                  <span className="select-wrap">
                    <select
                      {...a11y}
                      className="select"
                      value={previewStatus}
                      onChange={(e) => setPreviewStatus(e.target.value as 'Booked' | 'InProgress')}
                    >
                      <option value="Booked">Booked</option>
                      <option value="InProgress">InProgress</option>
                    </select>
                  </span>
                )}
              </Field>
              <Field label="Estimated total ($)">
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="number"
                    value={previewEstimate}
                    onChange={(e) => setPreviewEstimate(Number(e.target.value))}
                  />
                )}
              </Field>
              {previewStatus === 'Booked' ? (
                <>
                  <Field label="Minutes since booked">
                    {(a11y) => (
                      <input
                        {...a11y}
                        className="field"
                        type="number"
                        value={previewMinsSinceBooked}
                        onChange={(e) => setPreviewMinsSinceBooked(Number(e.target.value))}
                      />
                    )}
                  </Field>
                  <Field label="Hours until scheduled start">
                    {(a11y) => (
                      <input
                        {...a11y}
                        className="field"
                        type="number"
                        value={previewHoursToStart}
                        onChange={(e) => setPreviewHoursToStart(Number(e.target.value))}
                      />
                    )}
                  </Field>
                </>
              ) : (
                <>
                  <Field label="Hourly rate ($)">
                    {(a11y) => (
                      <input
                        {...a11y}
                        className="field"
                        type="number"
                        value={previewHourlyRate}
                        onChange={(e) => setPreviewHourlyRate(Number(e.target.value))}
                      />
                    )}
                  </Field>
                  <Field label="Hours worked">
                    {(a11y) => (
                      <input
                        {...a11y}
                        className="field"
                        type="number"
                        step="0.1"
                        value={previewHoursWorked}
                        onChange={(e) => setPreviewHoursWorked(Number(e.target.value))}
                      />
                    )}
                  </Field>
                </>
              )}
            </div>

            <DescriptionList>
              <InfoRow label="Resulting fee">${preview.fee.toFixed(2)}</InfoRow>
              <InfoRow label="Tradie share">${preview.tradie.toFixed(2)}</InfoRow>
              <InfoRow label="Platform share">${preview.platform.toFixed(2)}</InfoRow>
              <InfoRow label="Rule">{preview.note}</InfoRow>
            </DescriptionList>
          </div>
        </div>
      </div>
    </section>
  );
};
