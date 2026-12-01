import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  fetchAdminServices,
  updateServiceRequirements,
  type AdminService,
  type ServiceRequirementsRequest,
} from '../../../services/adminApi';

const KEY = ['admin', 'services'];

export const useAdminServices = () =>
  useQuery({ queryKey: KEY, queryFn: fetchAdminServices, staleTime: 60_000 });

export const useUpdateServiceRequirements = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, request }: { id: number; request: ServiceRequirementsRequest }) =>
      updateServiceRequirements(id, request),
    onSuccess: (updated) => {
      qc.setQueryData<AdminService[]>(KEY, (list) =>
        list?.map((s) => (s.id === updated.id ? updated : s)),
      );
    },
  });
};
