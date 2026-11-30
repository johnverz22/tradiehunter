import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  fetchCancellationSettings,
  updateCancellationSettings,
  type CancellationSettings,
} from '../../../services/adminApi';

const KEY = ['admin', 'settings', 'cancellation'];

export const useCancellationSettings = () =>
  useQuery({ queryKey: KEY, queryFn: fetchCancellationSettings, staleTime: 60_000 });

export const useUpdateCancellationSettings = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (dto: CancellationSettings) => updateCancellationSettings(dto),
    onSuccess: (updated) => {
      qc.setQueryData(KEY, updated);
    },
  });
};
