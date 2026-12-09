import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  createServiceCategory,
  createService,
  deleteService,
  deleteServiceCategory,
  fetchAdminServices,
  fetchServiceCategories,
  updateService,
  updateServiceCategory,
  type SaveCategoryRequest,
  type SaveServiceRequest,
} from '../../../services/adminApi';

const SERVICES = ['admin', 'services'];
const CATEGORIES = ['admin', 'service-categories'];

export const useAdminServices = () =>
  useQuery({ queryKey: SERVICES, queryFn: fetchAdminServices, staleTime: 60_000 });

export const useServiceCategories = () =>
  useQuery({ queryKey: CATEGORIES, queryFn: fetchServiceCategories, staleTime: 60_000 });

/** Any catalog change can alter counts, paths and order, so both lists are refetched. */
function useCatalogMutation<T>(mutationFn: (input: T) => Promise<unknown>) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn,
    onSettled: () =>
      Promise.all([
        qc.invalidateQueries({ queryKey: SERVICES }),
        qc.invalidateQueries({ queryKey: CATEGORIES }),
      ]),
  });
}

export const useSaveCategory = () =>
  useCatalogMutation(({ id, request }: { id?: number; request: SaveCategoryRequest }) =>
    id === undefined ? createServiceCategory(request) : updateServiceCategory(id, request),
  );

export const useDeleteCategory = () => useCatalogMutation(deleteServiceCategory);

export const useSaveService = () =>
  useCatalogMutation(({ id, request }: { id?: number; request: SaveServiceRequest }) =>
    id === undefined ? createService(request) : updateService(id, request),
  );

export const useDeleteService = () => useCatalogMutation(deleteService);
