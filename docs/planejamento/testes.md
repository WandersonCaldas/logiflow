# Estratégia de testes

Implementar e executar em Docker Compose com banco PostgreSQL e MinIO reais de teste, navegador headless e dataset fictício determinístico. Use time provider injetável para calendários, validade, expiração e retenção. Seeds devem conter duas empresas, duas filiais, dois depósitos e dois clientes por tenant, membros dos perfis-base, entregadores, veículos, encomendas com dois volumes e faturas com ajustes. IDs podem ser fixos no teste, PII deve ser fictícia. Rodar a mesma migration do produto. Não substituir integração de RLS ou armazenamento por mocks.

## Prioridades

- P0 em todo merge: login/revogação, isolamento, acesso ao arquivo, integridade financeira, custódia única, autorização por papel e estado, idempotência, concorrência, fluxo operacional administrativo e acesso isolado do cliente.
- P1 por pacote: testes TE do módulo, upload e planilhas, tarifas/SLA, alterações e estados raros, acessibilidade e impressão. Usar teste unitário nas fórmulas e transições puras, integração nos limites de infra e ponta a ponta em percursos entre módulos.
- Release: NT aplicáveis, jornadas E2E, browser, recuperação em ambiente isolado, evidência visual e auditoria independente. Evitar redundância de teste por cada controle de UI; comparar regras e efeitos.

## Testes transversais

| ID | Procedimento e evidência |
| --- | --- |
| NT-01 | Testar tenants A/B em listas, totais, detalhe, tentativa de escrita, relações, job e download. Usar runtime do PostgreSQL sem contexto e reaproveitar conexão em A e B. Evidência: zero IDs cruzados. |
| NT-02 | Testar escopo por filial, destinatário, cliente, matriz de papéis e transferências bilaterais; incluir acesso direto e listagem com filtros de terceiros. |
| NT-03 | Verificar expiração, login neutro, MFA, revogação, troca de contexto, rotação/reuso de refresh, cookies, cache e CSRF em sessões fictícias. |
| NT-04 | Revisar baseline ASVS e Top 10, configurações, dependências, logs, CSP, autorização e limites do fluxo. Registrar relatório, versão, risco e reteste dos controles. |
| NT-05 | Dataset de arquivos com formatos aceitos e inválidos, tamanho, MIME, extensão, grande descompressão, estado da quarentena e download após revogação. |
| NT-06 | Rodar comandos concorrentes sobre IDs iguais, versões antigas, transições e repetição de eventos da outbox. Injetar interrupção de worker/commit e verificar exatamente um resultado de domínio. |
| NT-07 | Confirmar trilha e transação junto ao comando, erro e leitura sensível. Verificar privilégio do runtime e ausência de segredos nas evidências. |
| NT-08 | Preparar perfil RNF-08, aquecer 5 min e medir 15 min com cenário misto de 75% leituras, 20% comandos e 5% jobs. Salvar p50/p95/p99, erro e latência de otimização, versão e hardware. |
| NT-09 | CSV/XLSX com máximos suportados e retomada de job sob lease. Conferir linha final, distribuição física de volumes, memória e prazos. |
| NT-10 | Subir checkout limpo por comando do Compose, verificar health, parar e reiniciar, checar persistência e upgrade; verificar fechamento de portas internas. |
| NT-11 | Restaurar backup de aplicação e MinIO em rede isolada, medir RTO/RPO e confrontar manifesto, amostras de custódia e saldo financeiro. |
| NT-12 | Interromper dependência em homologação, verificar readiness, resposta de contingência e recuperação. Instrumentar disponibilidade a cada minuto. |
| NT-13 | Axe mais revisão manual de teclado, leitor, contraste, foco, autenticação acessível, alternativa a drag, mensagens, zoom e reflow. |
| NT-14 | Conferir HTML inicial sem JS, canonical, metadados, robots, sitemap e três execuções Lighthouse mobile. |
| NT-15 | Testar 320/768/1280/1920 px, locale, horário brasileiro e fim de mês. Chromium e Firefox nos fluxos críticos e smoke WebKit. |
| NT-16 | Conferir inventário de dados fictícios, teste de hold e expurgo em banco, arquivo, projeção e backup restaurado. |
| NT-17 | Gerar OpenAPI em container, validar exemplos, simular erro tipado e comparar compatibilidade de schema; confirmar Scalar e restrição por ambiente. |
| NT-18 | Verificar arquivo LICENSE, avisos de dependências, SBOM, links e acesso ao fonte correspondente à versão buildada. |
| NT-19 | Abrir PDFs em headless, validar páginas, dimensões e revisão, decodificar Code 128/QR e imprimir amostra em escala 1:1 em homologação quando disponível. |
| NT-20 | Rodar FL-01–05 desabilitando SMTP e rede externa e usando leitura por teclado; operar todas as transições pelo portal administrativo. Prova manual apenas onde parametrizada. |
| NT-21 | Revisar e registrar auditoria independente, corrigir e retestar achados críticos/altos, atribuir responsáveis e prazo aos demais. |
| NT-22 | Inspecionar árvore, dependências e compose; backend/frontend únicos, tecnologias e limites arquiteturais atendidos. |
| NT-23 | Correlacionar comando, evento e job por correlationId. Exercitar alerta de dependência, backlog e backup; verificar mascaramento de logs. |

Registrar evidência com comando/container, versão, IDs, dataset, resultado e localização do artefato sob acesso apropriado. Persistir no Git apenas resumos e dados fictícios compactos. Falha de caso obrigatório impede aprovação desse item. Critérios do módulo especificam variantes adicionais.
