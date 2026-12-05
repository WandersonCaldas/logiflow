import { useCallback, useMemo, useState } from 'react';
import { isApiError, mapFieldErrors, problemMessage } from '../api/problem';
import { fieldId } from '../components/form';

export interface FormErrorsState {
  fields: Record<string, string>;
  general: string[];
}

/**
 * Estado de erros de formulário: validação local e tradução do problem+json (JSON Pointer em `errors`)
 * para mensagens por campo. Campos fora de `knownFields` vão para o resumo geral.
 */
export function useFormErrors(formId: string, knownFields: readonly string[]) {
  const [state, setState] = useState<FormErrorsState>({ fields: {}, general: [] });

  const fromError = useCallback(
    (e: unknown) => {
      if (isApiError(e) && e.errors.length > 0) {
        const mapped = mapFieldErrors(e.errors, knownFields);
        const general = mapped.general.length || Object.keys(mapped.fields).length ? mapped.general : [problemMessage(e)];
        setState({ fields: mapped.fields, general });
      } else {
        const protocol = isApiError(e) && e.traceId ? ` Protocolo ${e.traceId}.` : '';
        setState({ fields: {}, general: [problemMessage(e) + protocol] });
      }
    },
    [knownFields],
  );

  const setLocal = useCallback((fields: Record<string, string>) => {
    setState({ fields, general: [] });
    return Object.keys(fields).length === 0;
  }, []);

  const clear = useCallback(() => setState({ fields: {}, general: [] }), []);

  return useMemo(
    () => ({
      ...state,
      fromError,
      setLocal,
      clear,
      error: (path: string) => state.fields[path],
      id: (path: string) => fieldId(formId, path),
      formId,
    }),
    [state, fromError, setLocal, clear, formId],
  );
}
