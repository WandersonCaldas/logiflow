# Arquitetura técnica

Backend único em .NET 10, ASP.NET Core Web API e C# com Controllers convencionais, EF Core 10 e Npgsql 10. PostgreSQL 18 é o alvo inicial. API REST por URL em `/api/v1`, OpenAPI gerado pelo ASP.NET Core e referência Scalar. Frontend único React, TypeScript e Vite para site, administrativo e cliente, com rotas carregadas sob demanda. Nginx serve a entrada comum. MinIO S3 armazena binários. Docker Compose define execução e testes.

## Responsabilidades

```mermaid
flowchart LR
    N["Nginx"] --> F["Frontend React · site e portais"]
    N --> A["ASP.NET Core · Controllers e jobs"]
    A --> P[("PostgreSQL · schemas por responsabilidade")]
    A --> S[("MinIO · objetos privados")]
    A -. opcional .-> E["SMTP"]
```

Estrutura prevista `src/LogiFlow.Api/Modules/<Modulo>/` com Controllers, serviços de caso de uso, DTOs e configurações EF próximos do domínio. `src/LogiFlow.Web/src/features/` agrupa as respectivas fatias. `tests/` separa projetos de testes do domínio, integração e E2E. `infra/` contém Dockerfiles, Nginx e tarefas operacionais. Um DbContext com configurações por schema e uma sequência de migrations simplifica consultas transversais e transações. Projeto único backend com dependências diretas e explícitas. Usar composição do ASP.NET Core, sem Clean Architecture, MediatR, microsserviços, repositório genérico, camada de mensageria externa ou duplicação de modelos para operações simples.

Controllers autorizam, validam contrato HTTP e delegam ao serviço do módulo. Casos de uso protegem invariantes, chamam serviços proprietários de outros módulos quando um comando compartilha efeito síncrono e retornam modelos de resposta explícitos. Consultas projetam DTOs no banco. Comunicação eventual fica limitada a alertas, artefatos, análises e tarefas sem efeito necessário para validar o comando. Módulos acessam projeções ou serviços declarados. Mudanças em tabelas de outro módulo passam pelo serviço dono.

## Consistência e falhas

Transação por comando ou item independente, contendo mudança de domínio, evento, auditoria, registro idempotente e outbox quando aplicável. Para múltiplos volumes, bloquear IDs ordenados e validar estados dentro da transação. Em concorrência, constraints e lock por chave estável mandam na decisão final. Repetir transações com falha transitória limitada e propagá-las em erro tipado se ultrapassar o limite. Usar relógio injetável e timestamps UTC.

Worker do mesmo backend usa `BackgroundService`, lease por item e `SKIP LOCKED` com índice por disponibilidade. A seleção global de jobs retorna apenas identificadores mínimos e ocorre com credencial restrita; processamento abre unidade de trabalho escopada ao tenant/membro correto. Se execução falhar após gravar um item, retomar a partir do registro persistido. Notificação e PDF independentes podem reaparecer sem repetir efeito de negócio. Para arquivo, upload em quarentena e hash; gravar metadado pendente, validar objeto e mudar status com comparação de versão. Limpar órfãos com tolerância ao atraso e auditoria.

Views analíticas usam contexto RLS, escopos e projeções. Só adotar cache ou agregação incremental após medição. Worker e servidor HTTP suportam desligamento cooperativo e reutilizam o mesmo registro de configuração e serviços. Health liveness verifica processo, readiness verifica dependências essenciais e versão do schema. Respostas públicas de saúde mostram somente estado. Logs estruturados usam `requestId` e `correlationId`.

## Fronteiras transacionais principais

| Comando dono | Efeitos síncronos | Fora da transação imediata |
| --- | --- | --- |
| M10 aceitar | Snapshot de preço, relógio SLA, estado e event ledger | Renderização de documentos, aviso |
| M09 recolher | Coleta e posse individual com eventos | Aviso |
| M13 liberar | Carga, custódia, romaneio, rota e reservas | Indicadores e aviso |
| M16 concluir | Tentativa, volumes, comprovante, evento, SLA e origem de encargo | PDF e projeções |
| M19 confirmar reversa | Caso, custódia, prova, origem de ajuste e evento | Aviso e exportações |
| M21 emitir ou baixar | Encargos, fatura, financeiro, trilha e outbox | Renderização de PDF e aviso |
| M22 fechar/pagar | Lote, itens exclusivos, saldo e trilha | Relatórios |

IDs e invariante do efeito financeiro são persistidos com o evento operacional no mesmo commit. Se a projeção do cálculo for assíncrona, emissão/fechamento exige todas as origens processadas no recorte e bloqueia na presença de pendência. Jobs não executam chamadas de rede dentro de uma transação de banco.
