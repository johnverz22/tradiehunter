import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  fetchVerificationSettings,
  updateVerificationSettings,
  type VerificationSettings,
} from '../../../services/adminApi';

const KEY = ['admin', 'settings', 'verification'];

export const useVerificationSettings = () =>
  useQuery({ queryKey: KEY, queryFn: fetchVerificationSettings, staleTime: 60_000 });

export const useUpdateVerificationSettings = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (dto: VerificationSettings) => updateVerificationSettings(dto),
    onSuccess: (updated) => {
      qc.setQueryData(KEY, updated);
    },
  });
};
