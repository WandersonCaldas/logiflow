# Contrato HTTP

Todas as operações de aplicação usam `/api/v1`. `/admin` e `/cliente` nos contratos são segmentos da API, separados das rotas React. `/auth` trata conta e sessão. A landing page usa HTML prerenderizado e nenhum endpoint dinâmico público de rastreamento. OpenAPI em `/openapi/v1.json`, Scalar em `/referencia-api`, ambos habilitados em desenvolvimento e restritos em produção. O contrato público da API pode ser distribuído como artefato revisado.

## Serialização e rotas

- JSON UTF-8, camelCase, enums textuais do contrato, UUID em texto, dinheiro/decimal em string com ponto, datas ISO 8601 e timestamp com offset. Respostas UTC com sufixo Z; formulários mostram offset/fuso de operação.
- No bloco Entrada de cada endpoint, campos separados por vírgula são JSON, salvo GET (query), path, multipart ou cookie explícito. Campos opcionais têm `?`. `+` acrescenta campos ao tipo no mesmo objeto. `—` significa ausência de corpo. Campo desconhecido retorna 400. PATCH parcial preserva campo omitido, aceita nulo apenas em campo anulável e distingue limpeza de omissão.
- `Q` aceita `page` (1+), `pageSize` (25, 50 ou 100, padrão 25), `sort` com único campo da tabela e `-campo` para decrescente, e `q` com 2–120 caracteres. Busca usa somente campos anunciados na tela. Filtros adicionais são os do endpoint e são tipados pelo DTO correspondente. Vínculos usam UUID, `active/unread/needsAction` são booleanos, `from/to` são data do corte local, salvo declaração de timestamp. Intervalo padrão de listas com recorte é 30 dias e máximo interativo 366. Filtros desconhecidos ou com enum inválido retornam 400. Ordenação padrão é `-createdAt` e `id` crescente para desempate; a cronologia de eventos usa `-occurredAt` com sequência como desempate.
- `Page<T>` é `{ items:T[], page:i32, pageSize:i32, total:i64 }`. Retornar 200 com lista vazia. Consultas paginadas aplicam todos os filtros de segurança na lista e no total.
- Pessoa autenticada usa `Authorization: Bearer` para recursos. Cabeçalho por cliente/tenant jamais define escopo. `If-Match` com ETag forte da versão é obrigatório na atualização de recurso existente, incluindo comandos de estado e publicação que endereçam um ID. Criação via PUT exige `If-None-Match: *`. Quando o ETag de um item visível for necessário, DTO com versão traz `version` e detalhe devolve `ETag: "v<version>"`. Consultas POST sem mutação não exigem condição. Subcomando usa ETag do recurso endereçado ou do agregado pai se o URL tiver subrecurso sem versão própria. Autenticação e marcar notificação de leitura seguem seus contratos.
- POST mutável, geração de jobs e itens de lote exigem `Idempotency-Key` (UUID v4); login, refresh, logout, MFA e recuperação usam guarda específica de sessão, não chave de replay. A chave fica vinculada a tenant, ator, ação e hash canônico de entradas significativas, incluindo alvo. Repetição igual devolve o mesmo resultado de negócio, com representação autorizada novamente. Divergência retorna 409. TTL mínimo 72 h para registro de replay e invariantes únicas duráveis para evitar duplicidade após TTL. Nunca guardar tokens ou resposta contendo segredos em replay.
- Lote é `{ items:[{ itemKey:id, id:id, version:i64, action:str, payload:T }] }`, 1–500 itens com IDs e itemKeys sem repetição. Efeito por item, independente, com detalhe `itemKey, id, status, code?, resultResourceId?`. Validar capacidade do comando e a de cada item, inclusive se foi enfileirado por usuário que perdeu grants. Sem mutação em prévia.
- Criação retorna 201 e `Location` do recurso quando existe leitura correspondente. Aceitação assíncrona retorna 202 `JobRef`, com `Location` da ficha de processamento quando aplicável. Resposta sem status explícito usa 200. Downloads usam `Content-Disposition: attachment`, MIME correto, `Cache-Control: private, no-store` e `X-Content-Type-Options: nosniff`. Arquivo lógico ainda pendente retorna 409; arquivo expirado retorna 410 só a quem tem visibilidade.

## Erros normativos

`application/problem+json` conforme RFC 9457. Campos `type` (URI estável), `title`, `status`, `code`, `traceId`, `detail` em português e opcional `errors:FieldError[]`, `currentVersion` ou `dependencies` escopados. Sem SQL, token, URL de objeto, stack trace ou dados externos ao contexto.

| HTTP | code | Comportamento na tela |
| --- | --- | --- |
| 400 | ENTRADA_INVALIDA, MODELO_INVALIDO | Mostrar resumo e foco no primeiro campo; manter formulário. |
| 401 | SESSAO_INVALIDA | Tentar refresh uma vez em leituras ou replay idempotente; senão voltar ao acesso. |
| 403 | SEM_PERMISSAO | Ocultar ação e exibir acesso restrito. |
| 404 | NAO_ENCONTRADO | Mesmo corpo para ausência e recurso de outro escopo. |
| 409 | ESTADO_INVALIDO, DEPENDENCIA_ATIVA, RECURSO_RESERVADO, CHAVE_REUTILIZADA, REFERENCIA_DUPLICADA, ARQUIVO_PENDENTE | Recarregar as dependências visíveis ou corrigir seleção. |
| 410 | RESULTADO_EXPIRADO | Permitir nova solicitação se autorizada. |
| 412 | VERSAO_DESATUALIZADA | Preservar rascunho local e oferecer recarregar/comparar. |
| 413 | ARQUIVO_GRANDE, LOTE_GRANDE | Exibir tamanho permitido. |
| 415 | TIPO_NAO_SUPORTADO | Exibir formatos autorizados. |
| 422 | FORA_COBERTURA, REGRA_VIOLADA, PROVA_OBRIGATORIA, TARIFA_AUSENTE, LIMITE_TENTATIVAS, CONFERENCIA_DIVERGENTE | Apresentar causa e próximo passo possível. |
| 428 | PRECONDICAO_OBRIGATORIA | Atualizar versão antes do comando. |
| 429 | LIMITE_REQUISICOES | Respeitar `Retry-After` e informar quando tentar novamente. |
| 500/503 | ERRO_INTERNO, INDISPONIVEL | Exibir protocolo, manter dados em memória e retentar com a mesma chave quando aplicável. |

OpenAPI menciona segurança, path/query, payload, exemplos fictícios, tipos, problemas e limites por ação. CI confere diferenças removendo alterações de formatação. Atualizações incompatíveis seguem nova versão de URL, com janela documentada para migração.
