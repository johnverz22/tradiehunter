import React, { useState } from 'react';
import api from '../../services/api';
import { Banner } from '../../components/Banner';
import { Button } from '../../components/Button';
import { Field } from '../../components/Field';
import { apiMessage } from './lib/apiMessage';

interface CodeStepProps {
  email: string;
  challenge: string;
  onVerified: () => void;
  /** Repeats the password step, which emails a new code and a new challenge. */
  onResend: () => Promise<void>;
  onBack: () => void;
}

/** Second step of sign-in: the emailed code. */
export const CodeStep: React.FC<CodeStepProps> = ({ email, challenge, onVerified, onResend, onBack }) => {
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(false);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setIsLoading(true);
    setError(null);
    try {
      await api.post('/auth/admin-verify-code', { email, challenge, code: code.trim() });
      onVerified();
    } catch (err: unknown) {
      setError(apiMessage(err, 'Could not check the code. Try again.'));
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <form onSubmit={submit} noValidate>
      {error && (
        <Banner variant="error" title="Code not accepted">
          {error}
        </Banner>
      )}
      <Field label="Sign-in code" help="The code expires in 10 minutes.">
        {(control) => (
          <input
            {...control}
            className="field"
            autoFocus
            inputMode="numeric"
            autoComplete="one-time-code"
            maxLength={6}
            value={code}
            onChange={(e) => setCode(e.target.value)}
          />
        )}
      </Field>
      <Button type="submit" kind="accent" size="lg" block loading={isLoading} disabled={code.trim().length !== 6}>
        Verify code
      </Button>
      <Button kind="ghost" block onClick={() => void onResend()}>
        Send a new code
      </Button>
      <Button kind="ghost" block onClick={onBack}>
        Back
      </Button>
    </form>
  );
};
