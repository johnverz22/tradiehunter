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
 * W7.3: the menu for the active payment mode. In Direct mode the platform's own money queues (payments,
 * payouts, refunds) are hidden once they are empty; in Platform mode the fee pages are hidden unless fee
 * work is still open. A queue with items is always shown, so nothing is stranded by a mode switch.
 * Counts that have not loaded yet hide nothing.
 */
export function navItemsFor(mode: 'Platform' | 'Direct' | undefined, open: AdminOpenItems | undefined): NavItem[] {
  const direct = mode === 'Direct';
  const feeWorkOpen = !!open && open.pendingFeeReceipts + open.overdueFeeStatements > 0;
  return navItems.filter((item) => {
    if (FEE_PAGES.includes(item.to)) return direct || feeWorkOpen;
    const queue = PLATFORM_QUEUES[item.to];
    if (queue && direct && open) return open[queue] > 0;
    return true;
  });
}
