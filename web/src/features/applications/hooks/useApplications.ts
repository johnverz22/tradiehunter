import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  claimApplication,
  fetchApplication,
  fetchApplications,
  releaseApplication,
} from '../../../services/adminApi';

const KEY = ['admin', 'applications'] as const;

export const useApplications = (params: { page: number; pageSize: number }) =>
  useQuery({
    queryKey: [...KEY, 'list', params],
    queryFn: () => fetchApplications(params),
    refetchInterval: 30_000,
    staleTime: 15_000,
  });

export const useApplication = (userId: string) =>
  useQuery({
    queryKey: [...KEY, 'detail', userId],
    queryFn: () => fetchApplication(userId),
    enabled: !!userId,
    refetchInterval: 60_000,
  });

export const useClaimApplication = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ userId, takeOver }: { userId: string; takeOver?: boolean }) =>
      claimApplication(userId, takeOver),
    onSuccess: () => qc.invalidateQueries({ queryKey: KEY }),
  });
};

export const useReleaseApplication = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (userId: string) => releaseApplication(userId),
    onSuccess: () => qc.invalidateQueries({ queryKey: KEY }),
  });
};
