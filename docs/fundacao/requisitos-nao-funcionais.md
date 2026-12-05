# Requisitos não funcionais

O aceite por requisito identifica pacote, cenário obrigatório e critério mensurável. A [estratégia de testes](../planejamento/testes.md) define execução e evidência.

| ID | Requisito e métrica de aceitação | Pacote | Teste |
| --- | --- | --- | --- |
| RNF-01 | Isolamento empresa: zero leituras, contagens ou mutações entre tenants em API, SQL com runtime, jobs, relatórios e arquivos. | PK-01, PK-13 | NT-01 |
| RNF-02 | Isolamento por filial e cliente: zero acesso fora dos vínculos e projeções autorizadas; validar casos bilaterais de transferência. | PK-01, PK-07, PK-13 | NT-02 |
| RNF-03 | Sessão tem revogação no próximo acesso, refresh rotativo, TOTP por papel privilegiado em produção e credencial fora de storage do navegador. | PK-01, PK-13 | NT-03 |
| RNF-04 | Entradas e segurança verificadas com controles aplicáveis do OWASP Top 10 2025 e ASVS 5 nível 2, com evidências e resolução de críticos/altos. | PK-13, PK-14 | NT-04 |
| RNF-05 | Arquivos em bucket privado, quarentena e assinatura obrigatórias. Zero download não autorizado. Rejeitar corpo acima dos limites e formatos incompatíveis. | PK-01, PK-06, PK-13 | NT-05 |
| RNF-06 | Um efeito de domínio por comando idempotente; concorrência não duplica pagamentos, ocorrências, números, custódia, importação ou reserva. | PK-01, PK-07, PK-10, PK-13 | NT-06 |
| RNF-07 | Mudança crítica com auditoria transacional, ator, escopo e motivo conforme catálogo. Rotinas da app impedidas de alterar trilha. | PK-01, PK-12, PK-13 | NT-07 |
| RNF-08 | Perfil de referência: VPS 4 vCPU, 16 GiB, SSD, dataset 2 tenants, 20 filiais, 50 clientes, 100 mil encomendas e 300 mil volumes por tenant. Com 30 usuários concorrentes, 10 req/s mistas por 15 min, p95 de consulta operacional ≤500 ms, comando síncrono ≤900 ms; erros 5xx <0,5%. Otimização de 300 paradas e 30 recursos ≤60 s. | PK-08, PK-13 | NT-08 |
| RNF-09 | Lotes de 500 itens, importação de 10 mil linhas e exportação de 100 mil linhas em filas com progresso, retomada e memória bounded; sob referência e sem outros lotes grandes, importação e exportação terminam em ≤5 min por job. | PK-06, PK-11, PK-13 | NT-09 |
| RNF-10 | Todo build, configuração, migrations, teste e rotina da aplicação ocorre em Docker. Um comando deixa ambiente dev saudável e reinício preserva dados. | PK-01, PK-14 | NT-10 |
| RNF-11 | Backup cifrado fora do host, restauração consistente, RPO ≤24 h e RTO ≤4 h na referência. | PK-14 | NT-11 |
| RNF-12 | Disponibilidade alvo provisória de 99,5% mensal, medida externamente por checks a cada minuto, incluindo manutenção; documentar VPS única. Processos voltam com reinício e dependências transitórias. | PK-14 | NT-12 |
| RNF-13 | WCAG 2.2 AA em site e portais, zero violação automática grave e critérios manuais aplicáveis verificados, teclado e zoom. | PK-02, PK-13 | NT-13 |
| RNF-14 | Site público SSR estático/prerender com title, canonical, description, robots e sitemap. Em Lighthouse mobile, mediana de três execuções com LCP ≤2,5 s e CLS ≤0,10 no perfil padrão. | PK-02, PK-13 | NT-14 |
| RNF-15 | Layout de 320 a 1920 px, PT-BR, BRL, Unicode, datas por fuso IANA, teclado e leitores físicos; fluxo crítico testado em Chromium e Firefox, e smoke WebKit. | PK-01, PK-13 | NT-15 |
| RNF-16 | Nenhum dado real em dev, CI, documentação ou demo. Dados e logs mínimos em produção, com retenção, anonimização e legal hold observáveis. | PK-12, PK-13 | NT-16 |
| RNF-17 | API versionada e documentada com OpenAPI/Scalar. Diff sem quebra em v1, exemplos fictícios e erros tipados coerentes. | PK-01, PK-13 | NT-17 |
| RNF-18 | AGPL-3.0 preservada, licenças verificadas e código-fonte correspondente identificável pela versão publicada. | PK-02, PK-14 | NT-18 |
| RNF-19 | Etiqueta 100×150/A4, minuta, romaneio, comprovante e fatura legíveis e imprimíveis, com versão e código conferido. | PK-04, PK-08, PK-09, PK-10, PK-13 | NT-19 |
| RNF-20 | Operação essencial no portal administrativo com registro manual, mesmo sem SMTP, geocodificação, mapa, leitor, webhooks ou app externo. | PK-13 | NT-20 |
| RNF-21 | Auditoria independente após implementação e antes da liberação, incluindo escopo, achados, correções, retestes e responsáveis. | PK-14 | NT-21 |
| RNF-22 | Manutenibilidade: monolito modular único, frontend único, Nginx, MinIO, PostgreSQL e contratos REST, sem dependências proibidas. Padrões, instruções e testes ficam no Git. | PK-01, PK-13 | NT-22 |
| RNF-23 | Logs e métricas permitem correlacionar uma operação com API, worker, banco e arquivo. Sem conteúdo sensível em logs. Alerta de readiness, fila e backup é exercitado. | PK-01, PK-14 | NT-23 |
