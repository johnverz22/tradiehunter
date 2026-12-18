// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { FeeReceiptDialog } from './FeeReceiptDialog';

afterEach(cleanup);

function setup(kind: 'verify' | 'reject', declared = 12.5) {
  const onVerify = vi.fn();
  const onReject = vi.fn();
  const onCancel = vi.fn();
  render(
    <FeeReceiptDialog
      kind={kind}
      declaredAmount={declared}
      balance={20}
      onVerify={onVerify}
      onReject={onReject}
      onCancel={onCancel}
    />,
  );
  return { onVerify, onReject, onCancel, user: userEvent.setup() };
}

describe('FeeReceiptDialog (verify)', () => {
  it('starts with the declared amount and verifies exactly what is in the field', async () => {
    const { onVerify, user } = setup('verify');
    const field = screen.getByLabelText(/amount received/i) as HTMLInputElement;
    expect(field.value).toBe('12.50');

    await user.clear(field);
    await user.type(field, '10');
    expect(screen.getByText(/differs from the declared amount/i)).toBeTruthy();
    await user.click(screen.getByRole('button', { name: /verify payment/i }));

    expect(onVerify).toHaveBeenCalledWith(10);
  });

  it('refuses an invalid amount and says why', async () => {
    const { onVerify, user } = setup('verify');
    const field = screen.getByLabelText(/amount received/i);
    await user.clear(field);
    await user.type(field, '1.234');
    await user.click(screen.getByRole('button', { name: /verify payment/i }));

    expect(onVerify).not.toHaveBeenCalled();
    expect(screen.getByText(/dollars and cents/i)).toBeTruthy();
  });
});

describe('FeeReceiptDialog (reject)', () => {
  it('needs a reason before it rejects, then sends it trimmed', async () => {
    const { onReject, user } = setup('reject');
    await user.click(screen.getByRole('button', { name: /reject receipt/i }));
    expect(onReject).not.toHaveBeenCalled();
    expect(screen.getByText(/say why/i)).toBeTruthy();

    await user.type(screen.getByLabelText(/reason/i), '  Wrong account  ');
    await user.click(screen.getByRole('button', { name: /reject receipt/i }));
    expect(onReject).toHaveBeenCalledWith('Wrong account');
  });

  it('cancels without sending anything', async () => {
    const { onReject, onVerify, onCancel, user } = setup('reject');
    await user.click(screen.getByRole('button', { name: /cancel/i }));
    expect(onCancel).toHaveBeenCalled();
    expect(onReject).not.toHaveBeenCalled();
    expect(onVerify).not.toHaveBeenCalled();
  });
});
