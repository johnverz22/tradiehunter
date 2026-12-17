import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  fetchPaymentSettings,
  updatePaymentSettings,
  type PaymentSettings,
} from '../../../services/adminApi';

const KEY = ['admin', 'settings', 'payments'];

export const usePaymentSettings = () =>
  useQuery({ queryKey: KEY, queryFn: fetchPaymentSettings, staleTime: 60_000 });

export const useUpdatePaymentSettings = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (dto: PaymentSettings) => updatePaymentSettings(dto),
    onSuccess: (updated) => {
      qc.setQueryData(KEY, updated);
    },
  });
};
