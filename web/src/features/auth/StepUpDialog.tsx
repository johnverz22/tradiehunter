import React, { useCallback, useEffect, useRef, useState } from 'react';
import api from '../../services/api';
import { setStepUpPrompt } from '../../services/stepUp';
import { Banner } from '../../components/Banner';
import { Button } from '../../components/Button';
import { Field } from '../../components/Field';
import { Modal } from '../../components/Modal';
import { apiMessage } from './lib/apiMessage';

interface Waiting {
  resolve: () => void;
  reject: (reason: Error) => void;
}

/** Asks for an emailed code before a refund, payout or invite goes through. */
export const StepUpDialog: React.FC = () => {
  const [open, setOpen] = useState(false);
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(false);
  const waiting = useRef<Waiting | null>(null);

  const send = useCallback(async () => {
    setError(null);
    try {
      await api.post('/auth/admin-step-up/send');
    } catch (err: unknown) {
      setError(apiMessage(err, 'Could not email a code. Try again.'));
    }
  }, []);

  useEffect(
    () =>
      setStepUpPrompt(
        () =>
          new Promise<void>((resolve, reject) => {
            waiting.current = { resolve, reject };
            setCode('');
            setOpen(true);
            void send();
          }),
      ),
    [send],
  );

  const cancel = useCallback(() => {
    setOpen(false);
    waiting.current?.reject(new Error('cancelled'));
    waiting.current = null;
  }, []);

  // This dialog can sit over another one: Esc must close only this one.
  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      e.preventDefault();
      e.stopPropagation();
      cancel();
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [open, cancel]);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setIsLoading(true);
    setError(null);
    try {
      await api.post('/auth/admin-step-up/verify', { code: code.trim() });
      setOpen(false);
      waiting.current?.resolve();
      waiting.current = null;
    } catch (err: unknown) {
      setError(apiMessage(err, 'Could not check the code. Try again.'));
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={cancel}
      title="Confirm it is you"
      footer={
        <>
          <Button kind="secondary" onClick={cancel}>
            Cancel
          </Button>
          <Button
            type="submit"
            form="step-up-form"
            kind="accent"
            loading={isLoading}
            disabled={code.trim().length !== 6}
          >
            Confirm
          </Button>
        </>
      }
    >
      <form id="step-up-form" onSubmit={submit} noValidate>
        {error && (
          <Banner variant="error" title="Not confirmed">
            {error}
          </Banner>
        )}
        <p>We emailed you a 6-digit code. Enter it to continue.</p>
        <Field label="Confirmation code">
          {(control) => (
            <input
              {...control}
              className="field"
              inputMode="numeric"
              autoComplete="one-time-code"
              maxLength={6}
              value={code}
              onChange={(e) => setCode(e.target.value)}
            />
          )}
        </Field>
        <Button kind="ghost" size="sm" onClick={() => void send()}>
          Send a new code
        </Button>
      </form>
    </Modal>
  );
};
