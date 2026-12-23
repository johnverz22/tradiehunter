import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  decideWarning,
  fetchTradieReports,
  fetchUserWarnings,
  reviewTradieReport,
} from '../../../services/adminApi';

export const useTradieReports = (userId: string) =>
  useQuery({
    queryKey: ['admin', 'users', userId, 'reports'],
    queryFn: () => fetchTradieReports(userId),
    enabled: !!userId,
  });

export const useUserWarnings = (userId: string) =>
  useQuery({
    queryKey: ['admin', 'users', userId, 'warnings'],
    queryFn: () => fetchUserWarnings(userId),
    enabled: !!userId,
  });

export const useReviewReport = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (reportId: number) => reviewTradieReport(reportId),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin', 'users'] }),
  });
};

export const useDecideWarning = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, outcome, note }: { id: number; outcome: 'Upheld' | 'Withdrawn'; note: string }) =>
      decideWarning(id, outcome, note),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin', 'users'] }),
  });
};
