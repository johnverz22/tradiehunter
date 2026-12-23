import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  fetchUsers,
  fetchUserDetail,
  overrideVerifyUser,
  revokeVerifyOverride,
  verifyBankAccount,
  deactivateUser,
  reactivateUser,
  warnUser,
  suspendUser,
  resolveUserFlags,
  type UserListParams,
} from '../../../services/adminApi';

export const useUserList = (params: UserListParams) =>
  useQuery({
    queryKey: ['admin', 'users', params],
    queryFn: () => fetchUsers(params),
    staleTime: 30_000,
  });

export const useUserDetail = (id: string) =>
  useQuery({
    queryKey: ['admin', 'users', id],
    queryFn: () => fetchUserDetail(id),
    enabled: !!id,
    // Don't hammer the API on 404 — the id is simply invalid.
    retry: (failureCount, error: unknown) => {
      if (
        typeof error === 'object' &&
        error !== null &&
        'response' in error &&
        typeof (error as { response?: { status?: number } }).response?.status === 'number' &&
        (error as { response: { status: number } }).response.status === 404
      ) {
        return false;
      }
      return failureCount < 2;
    },
  });

/** 13b A4: verify by hand. The reason is mandatory and goes in the audit log. */
export const useOverrideVerify = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => overrideVerifyUser(id, reason),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin', 'users'] });
      qc.invalidateQueries({ queryKey: ['admin', 'applications'] });
    },
  });
};

export const useRevokeVerifyOverride = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => revokeVerifyOverride(id, reason),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin', 'users'] });
      qc.invalidateQueries({ queryKey: ['admin', 'applications'] });
    },
  });
};

/** 13b A7: confirm (or withdraw confirmation) that the payout account matches the tradie. */
export const useVerifyBank = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, verified, note }: { id: string; verified: boolean; note?: string }) =>
      verifyBankAccount(id, verified, note),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin', 'users'] });
      qc.invalidateQueries({ queryKey: ['admin', 'applications'] });
    },
  });
};

export const useDeactivateUser = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => deactivateUser(id, reason),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin', 'users'] }),
  });
};

export const useReactivateUser = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, note }: { id: string; note: string }) => reactivateUser(id, note),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin', 'users'] }),
  });
};


export const useWarnUser = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, reason, reportId }: { id: string; reason: string; reportId?: number }) =>
      warnUser(id, reason, reportId),
    // Reports and warnings sit under the same key prefix, so they refresh too.
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin', 'users'] }),
  });
};

export const useSuspendUser = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => suspendUser(id, reason),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin', 'users'] }),
  });
};

export const useResolveUserFlags = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => resolveUserFlags(id),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin', 'users'] }),
  });
};
