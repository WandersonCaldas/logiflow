# Modelo de dados e integridade

Cada módulo possui o dicionário de entidades e chaves do domínio. A migration inicial define schemas por responsabilidade.

| Schema | Responsabilidade | Módulos |
| --- | --- | --- |
| iam | Conta global restrita, vínculo, perfil e sessão | M02 |
| org | Tenant, filial, depósito, cliente, agenda, frota e serviço | M03–M06 |
| ops | Solicitações, volumes, documentos de rota, execução, custódia e reversa | M09–M19 |
| sla | Regras versionadas, relógios e pausas | M20 |
| billing | Tarifas, encargos, faturas, livro, comissões | M07, M21, M22 |
| io | Importação, artefato de origem, etiquetas e binários | M08, M11, M23 |
| cfg | Operação, calendário e códigos versionados | M25 |
| sys | Jobs, mensagens, idempotência, eventos e sequências técnicas | M23 e fundação |
| audit | Trilha e privacidade | M24 |

```mermaid
erDiagram
    TENANT ||--o{ FILIAL : contem
    TENANT ||--o{ CLIENTE : contrata
    TENANT ||--o{ VINCULO : autoriza
    FILIAL ||--o{ DEPOSITO : opera
    FILIAL }o--o{ CLIENTE : atende
    CLIENTE ||--o{ ENCOMENDA : solicita
    CLIENTE ||--o{ COLETA : solicita
    COLETA }o--o{ ENCOMENDA : recolhe
    ENCOMENDA ||--|{ VOLUME : agrupa
    VOLUME ||--o{ MOVIMENTO : encadeia
    ROTA ||--|{ PARADA : ordena
    ROTA ||--o{ ROMANEIO : documenta
    ROMANEIO ||--o{ EXPEDICAO : libera
    ENCOMENDA ||--o{ TENTATIVA : executa
    ENCOMENDA ||--o{ OCORRENCIA : trata
    ENCOMENDA ||--o{ REVERSA : resolve
    ENCOMENDA ||--o{ ENCARGO : origina
    FATURA ||--o{ ITEM_FATURA : inclui
    ENCARGO ||--o| ITEM_FATURA : consolida
```

## Metadados e convenções

- Nomes físicos snake_case. IDs UUID e chaves de negócio separadas. Toda tabela editável tem `id, created_at, updated_at, version` (bigint crescente, inicia em 1), `created_by`/ `updated_by` conforme escopo. Eventos append-only têm hora e origem em vez da versão editável. Use PK simples e UNIQUE escopada para FKs.
- T = tenantId obrigatório. B = branchId e C = clientId obrigatórios, salvo marca `?`. IDs de escopo não mudam após criação, exceto projeções de posse que preservam filial e cliente em cada movimento. As tabelas embutidas em agregados herdam e materializam o escopo para garantir FKs. T/B bilateral tem duas filiais obrigatórias. Registro global restrito identifica tenant/conta por rotina dedicada.
- `@schema.tabela` indica FK, composta por tenant e cliente quando ambos vinculados ao cliente. Em tabelas B, incluir filial se a associação deve pertencer à mesma filial. Relações interfiliais (transferências) validam origem/destino por FKs distintas. Defaults de cliente e destinatário validam vínculo no mesmo commit. Sem cascade de exclusão em históricos operacionais/financeiros. Filiais permitidas e coleções referenciáveis usam tabela de junção e FKs, mesmo quando representadas como arrays nos DTOs.
- Use `timestamptz`, `date`, `numeric(18,s)`, `bigint` e `text` com checks e comprimentos. Valores monetários e totais de precisão fixa. JSONB só para snapshots/versionamento, diffs, payloads de saída de job e valores compostos sem relações; schema e versão explícitos. Referências JSON de auditoria jamais autorizam acesso.
- Indexar escopo antes de ordenação e estado em filas; índice por `(tenant_id, client_id, created_at desc, id)` e por `(tenant_id, branch_id, status, created_at desc, id)` onde aplicável. Buscas textuais normalizam acentos e caixa, com índices compatíveis. Medir planos com dataset fictício e não paginar filtros em memória.
- Cada alteração tem precondição de versão e `UPDATE ... version = version + 1` ou concurrency token equivalente. Para movimentos, estado composto e numeração, usar locks por agregado, sequência privativa e constraints de unicidade. Exclusion constraints de reserva usam `tstzrange` e a extensão `btree_gist` no container PostgreSQL.

## Tabelas transversais adicionais

| Tabela | Escopo e campos | Restrição |
| --- | --- | --- |
| sys.idempotency | T/B?/C?, actorId, action, key, requestHash, resultRef, resultCode, expiresAt | UQ tenant, ator, ação e chave. Expurgo por prazo. Sem payload secreto. |
| sys.business_sequence | T/B, documentKind, year, lastValue | UQ tenant, filial, tipo e ano. Incremento com lock no mesmo commit do documento. Reinício do contador em novo ano local. |
| iam.membership_branch | T/B, membershipId, branchId | UQ vínculo e filial. Vincular alcance global somente por grant explícito no vínculo. |
| org.courier_branch | T/B, courierId, branchId | UQ entregador e filial. |
| sys.security_event | acesso restrito, eventType, accountKey?, correlationId, occurredAt, outcome | Sem senha, credenciais, chaves de recuperação ou conteúdo de arquivo. Chave pseudonimizada para antifraude. |
| sys.event_receipt | T/B?/C?, consumer, eventId, processedAt | UQ tenant, consumidor e evento. Grava junto do efeito. |

Além de RLS, usar constraints e filtros escopados para preservar integridade em todas as operações. O contrato de implantação define os papéis de banco e a reconciliação de artefatos MinIO.
