import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  fetchFeeLedger,
  fetchFeeStatement,
  fetchFeeStatements,
  fetchOpenItems,
  rejectFeeReceipt,
  verifyFeeReceipt,
  type FeeLedgerParams,
  type FeeStatementStatus,
} from '../../../services/adminApi';

const KEY = ['admin', 'fee-statements'] as const;

export const useFeeStatements = (status?: FeeStatementStatus) =>
  useQuery({
    queryKey: [...KEY, 'list', status ?? 'all'],
    queryFn: () => fetchFeeStatements(status),
    refetchInterval: 30_000,
    staleTime: 30_000,
  });

export const useFeeStatement = (id: number) =>
  useQuery({
    queryKey: [...KEY, 'detail', id],
    queryFn: () => fetchFeeStatement(id),
    enabled: id > 0,
  });

/** Verifying or rejecting changes the statement, the list, the menu counts and the tradie's freeze. */
export const useReviewFeeReceipt = (statementId: number) => {
  const qc = useQueryClient();
  const settle = () => {
    qc.invalidateQueries({ queryKey: KEY });
    qc.invalidateQueries({ queryKey: ['admin', 'open-items'] });
  };
  return {
    verify: useMutation({
      mutationFn: ({ receiptId, amount }: { receiptId: number; amount: number }) =>
        verifyFeeReceipt(statementId, receiptId, amount),
      onSuccess: settle,
    }),
    reject: useMutation({
      mutationFn: ({ receiptId, reason }: { receiptId: number; reason: string }) =>
        rejectFeeReceipt(statementId, receiptId, reason),
      onSuccess: settle,
    }),
  };
};

export const useFeeLedger = (params: FeeLedgerParams) =>
  useQuery({
    queryKey: ['admin', 'fee-ledger', params],
    queryFn: () => fetchFeeLedger(params),
    staleTime: 30_000,
  });

export const useOpenItems = () =>
  useQuery({
    queryKey: ['admin', 'open-items'],
    queryFn: fetchOpenItems,
    refetchInterval: 60_000,
    staleTime: 30_000,
  });
