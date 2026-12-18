import { useMemo } from 'react';
import { usePaymentSettings } from '../features/settings/hooks/usePaymentSettings';
import { useOpenItems } from '../features/fees/hooks/useFees';
import { navItemsFor } from './navItems';

/** The sidebar entries for the active payment mode (W7.3). */
export function useNavItems() {
  const { data: settings } = usePaymentSettings();
  const { data: open } = useOpenItems();
  return useMemo(() => navItemsFor(settings?.mode, open), [settings?.mode, open]);
}
