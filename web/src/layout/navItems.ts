import {
  LayoutDashboard,
  Users,
  Briefcase,
  ShieldCheck,
  AlertTriangle,
  Wallet,
  RotateCcw,
  ScrollText,
  Settings,
  Banknote,
  ClipboardCheck,
  Wrench,
  Receipt,
  ListOrdered,
} from 'lucide-react';
import type { NavItem } from './SidebarNav';
import type { AdminOpenItems } from '../services/adminApi';

export const navItems: NavItem[] = [
  { to: '/dashboard', label: 'Dashboard', Icon: LayoutDashboard },
  { to: '/users', label: 'Users', Icon: Users },
  { to: '/jobs', label: 'Jobs', Icon: Briefcase },
  { to: '/applications', label: 'Applications', Icon: ClipboardCheck },
  { to: '/credentials', label: 'Credentials', Icon: ShieldCheck },
  { to: '/payments', label: 'Payments', Icon: Wallet },
  { to: '/payouts', label: 'Payouts', Icon: Banknote },
  { to: '/refunds', label: 'Refunds', Icon: RotateCcw },
  { to: '/fee-statements', label: 'Fee statements', Icon: Receipt },
  { to: '/fee-ledger', label: 'Fee ledger', Icon: ListOrdered },
  { to: '/disputes', label: 'Disputes', Icon: AlertTriangle },
  { to: '/audit-logs', label: 'Audit Logs', Icon: ScrollText },
  { to: '/settings/services', label: 'Services', Icon: Wrench },
  { to: '/settings', label: 'Settings', Icon: Settings, end: true },
];

const PLATFORM_QUEUES: Record<string, keyof AdminOpenItems> = {
  '/payments': 'pendingPayments',
  '/payouts': 'pendingPayouts',
  '/refunds': 'pendingRefunds',
};
const FEE_PAGES = ['/fee-statements', '/fee-ledger'];

/**
 * W7.3 rule for one money page (`to` is the canonical nav path, e.g. '/payments' also
 * covers '/payments/overdue'): hidden in the inactive mode once its queue is empty.
 * A queue with items is always shown, so nothing is stranded by a mode switch.
 * Counts that have not loaded yet hide platform queues; fee pages stay hidden until
 * fee work is known open, matching the menu.
 */
export function moneyPageHidden(
  mode: 'Platform' | 'Direct' | undefined,
  open: AdminOpenItems | undefined,
  to: string,
): boolean {
  const direct = mode === 'Direct';
  const feeWorkOpen = !!open && open.pendingFeeReceipts + open.overdueFeeStatements > 0;
  if (FEE_PAGES.includes(to)) return !direct && !feeWorkOpen;
  const queue = PLATFORM_QUEUES[to];
  return !!queue && direct && !!open && open[queue] === 0;
}

/**
 * W7.3: the menu for the active payment mode. In Direct mode the platform's own money queues (payments,
 * payouts, refunds) are hidden once they are empty; in Platform mode the fee pages are hidden unless fee
 * work is still open. A queue with items is always shown, so nothing is stranded by a mode switch.
 * Counts that have not loaded yet hide nothing.
 */
export function navItemsFor(
  mode: 'Platform' | 'Direct' | undefined,
  open: AdminOpenItems | undefined,
  staffVerification?: boolean,
): NavItem[] {
  return navItems.filter(
    (item) => !moneyPageHidden(mode, open, item.to) && !reviewQueueHidden(staffVerification, open, item.to),
  );
}

const REVIEW_QUEUES = ['/applications', '/credentials'];

/** P14 (A6.2): with staff verification off, the review queues show only while they hold open items. */
export function reviewQueueHidden(
  staffVerification: boolean | undefined,
  open: AdminOpenItems | undefined,
  to: string,
): boolean {
  return REVIEW_QUEUES.includes(to) && staffVerification === false && open?.pendingCredentials === 0;
}
