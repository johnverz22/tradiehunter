import React from 'react';
import { Link } from 'react-router-dom';
import { usePaymentSettings } from '../features/settings/hooks/usePaymentSettings';
import { useOpenItems } from '../features/fees/hooks/useFees';
import { EmptyState } from '../components/EmptyState';
import { moneyPageHidden } from './navItems';

/**
 * W7.3 for routes: the sidebar hides mode-irrelevant money pages, but a typed URL still
 * reached them. `to` is the canonical nav path the page belongs to ('/payments' also
 * covers '/payments/overdue', '/fee-statements' covers '/fee-statements/:id'). Applies
 * the same rule as the menu — a queue with items stays reachable so nothing is
 * stranded by a mode switch. Settings or counts that haven't loaded yet hide nothing.
 */
export const PaymentModeGate: React.FC<{
  to: string;
  children: React.ReactNode;
}> = ({ to, children }) => {
  const { data: settings } = usePaymentSettings();
  const { data: open } = useOpenItems();

  if (!settings || !open || !moneyPageHidden(settings.mode, open, to)) {
    return <>{children}</>;
  }

  const direct = settings.mode === 'Direct';
  return (
    <EmptyState
      title={direct ? 'Hidden in Direct payment mode' : 'Hidden in Platform payment mode'}
      action={
        <Link to="/dashboard" className="btn btn-secondary">
          Back to dashboard
        </Link>
      }
    >
      {direct
        ? 'Homeowners pay tradies directly in this mode — the platform only tracks fee statements. This queue is empty, so it is hidden from the menu.'
        : 'Fee statements and the fee ledger only apply to Direct payment jobs. They reappear here if fee work is still open.'}
    </EmptyState>
  );
};
