import { QueryClient } from '@tanstack/react-query';
import { isApiError } from '../api/problem';

/** Cache de consultas: limpo na troca de contexto e no encerramento da sessão. */
export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      refetchOnWindowFocus: false,
      retry: (count, e) => {
        if (isApiError(e) && e.status >= 400 && e.status < 500) return false;
        return count < 2;
      },
    },
    mutations: { retry: false },
  },
});
