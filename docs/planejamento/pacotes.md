# Pacotes e ordem de execução

Cada pacote entrega uma fatia testável, inclusive esquema e migrations, backend, frontend, permissões, auditoria, erros, documentação e testes quando aplicáveis. As referências RF/RN e critérios por módulo são canônicos no [catálogo](../modulos/README.md) e na [matriz funcional](../rastreabilidade-funcional.md). A notação RF/RN Mxx abrange todos os IDs numerados daquele módulo. Dependência indica aprovação do contrato e integração da base requerida antes da aprovação do pacote sucessor.

| Pacote | Objetivo e escopo | Depende de | RF/RN ou RNF relacionados |
| --- | --- | --- | --- |
| PK-01 | Fundação, identidade, organização e execução dos ambientes | — | RF/RN M02, M03, M23; RNF-01–07, 10, 15, 17, 22–23 |
| PK-02 | Site institucional, SEO, demonstração e licença | PK-01 | RF/RN M01; RNF-13–14, 18 |
| PK-03 | Catálogos, regras versionadas, cobertura e frota | PK-01 | RF/RN M04–M06, M25; suporte a RN-20-01 |
| PK-04 | Núcleo de coletas, encomendas, rastreamento e impressão | PK-03, PK-05 | RF/RN M09–M11; RNF-19 |
| PK-05 | Tarifas, simulação e regras de contratação | PK-03 | RF/RN M07 |
| PK-06 | Planilhas, importação e execução de lotes | PK-04 | RF/RN M08; RNF-05, 09 |
| PK-07 | Custódia completa, conferência, transferências e expedição | PK-04, PK-08 | RF/RN M12–M13; RNF-02, 06 |
| PK-08 | Planejamento, frota reservada, roteirização e romaneios | PK-04 | RF/RN M14–M15; RNF-08, 19 |
| PK-09 | Entregas, exceções, provas e reversa | PK-07 | RF/RN M16–M19; RNF-19 |
| PK-10 | Financeiro, faturamento, recebimentos e comissões | PK-09 | RF/RN M21–M22; RNF-06, 19 |
| PK-11 | SLA completo, painéis, relatórios e exportação | PK-09, PK-10 | RF/RN M20; RNF-09 |
| PK-12 | Auditoria, privacidade e retenção | PK-01, PK-03 | RF/RN M24; RNF-07, 16 |
| PK-13 | Integração final, acessibilidade, desempenho e validação sistêmica | PK-02, PK-06, PK-10, PK-11, PK-12 | RF/RN M01–M25; RNF-01–09, 13–17, 19–20, 22 |
| PK-14 | Homologação de release, recuperação e auditoria independente | PK-13 | RNF-04, 10–12, 18, 21, 23 |

## Entregáveis, testes e aprovação

| Pacote | Entregáveis | Aceite e testes obrigatórios | Condição de aprovação adicional |
| --- | --- | --- | --- |
| PK-01 | Compose dev/produção, CI em Docker, Criação de tenant, autenticação, RLS, perfis-base e personalizados, UI comum, jobs, arquivo e notificação. Rotina de bootstrap e modelos versionados para as primeiras políticas. | TE M02/M03/M23. Convite inicial de cliente exige catálogo e habilitação de M04 no PK-03 para aceite integrado. NT-01/02/03/05/06/07/10/15/17/22/23 sobre endpoints implementados, dois tenants, duas filiais e dois clientes. Demo inicial navega nos três shells. | Revisão independente das políticas de banco e matriz de capacidades antes de liberar módulos de operação. |
| PK-02 | Páginas estáticas, landing, demonstração, conteúdo e links, documentação pública e redistribuição de fontes. | TE M01 e NT-13/14/18. Site navegável em celular, desktop e teclado, sem sessão privada. | Referências visuais transformadas em composição original e verificação de HTML, sitemap, versão e fonte correspondente. |
| PK-03 | Cadastros, disponibilidade, áreas, serviços e ajustes versionados com histórico. Inclui persistência e administração da política SLA necessária para configurar serviço. | TE M04/M05/M06/M25 e ensaio de vigência M20. Inativação, autorização, revisão de endereço e seleção de área determinística. | FK escopada, defaults definidos e revisões não alteram histórico. |
| PK-04 | Coletas e encomendas nos portais, aceite integrado ao preço, relógio transacional inicial, movimento mínimo de posse, eventos e documentos identificadores. | TE M09/M10/M11, mais aceite de snapshot M07, relógio no aceite e NT-19 de etiquetas/minutas. | Fluxo de criação a aceite e coleta executável no administrativo, preservando isolamento e cadeia de posse. |
| PK-05 | Tarifas, simulador, aprovação, prioridades e cálculo de ajustes. | TE M07 com testes unitários de faixas, prioridade e arredondamento. Integração do snapshot e ajuste no PK-04, fluxo de faturamento no PK-10. | Motor e contratos aprovados antes de PK-04. Fechamento integral M07 explicitamente condicionado à validação das integrações por PK-04 e PK-10. |
| PK-06 | Upload/modelos CSV/XLSX, prévia, confirmação, erro por linha, idempotência e retomada em ambos os portais. | TE M08 e NT-05/09 sobre formatos, corrida, retomada e isolamento. | Teste demonstra zero pedidos durante a prévia, zero duplicados e associação correta dos volumes. |
| PK-07 | Movimentos completos, triagem, inventário operacional de custódia, conciliação, transferências e saída. | TE M12/M13, NT-02/06, liberação física coordenada com PK-08 e não duplicação em concorrência. | Transferência e expedição fecham ponta a ponta com custódia atômica e registro de divergência. |
| PK-08 | Motor local, editor manual, reservas exclusivas de rota/frota, proposta e romaneio versionado. | TE M14/M15, NT-08 motor e NT-19 romaneio. Aceite de encerramento físico exercitado com PK-07 e PK-09. | Antes de PK-07, aprovar plano publicado e romaneio fechado para conferência. Encerramento integrado permanece pendente no módulo até o teste com PK-09. |
| PK-09 | Resultado de entrega, tentativas, correção, provas, reentrega, devolução e perdas nos portais. | TE M16–M19, NT-19 provas e E2E FL-03/04 incluindo romaneio e posse. | Reversões e cadeia física completas, e testes de projeção de cliente com PII e acesso negativo. |
| PK-10 | Encargos, fatura, recebimentos, comissões, acerto, estornos e área financeira cliente. Integra efeitos em M07, M16 e M19. | TE M21/M22, NT-06/19, FL-05, duas pessoas para aprovar, concorrência e replay. | Original e compensação reconciliáveis, fatura imutável, registros de pagamento auditáveis e PDF financeiro protegido. |
| PK-11 | Medição, pausas, alerta, dashboards, filtros, relatórios e artefatos. | TE M20, NT-09 exportar, denominador zero, recorte coerente, filtros de cliente e job revogado. | Conferência de mesma origem de dados entre relatório, indicadores e exportação. |
| PK-12 | Leitura da trilha, filtros, exportação, direitos de titular e legal hold. | TE M24, NT-07/16 com duplo ator e expurgo fictício que não rompe chaves. | Revisão independente de minimização e escopo, e validação sistêmica de todos os produtores em PK-13. |
| PK-13 | Produto completo validado com integrações, manualidade, acessibilidade, mercado alvo e exercício de carga. | NT indicados, TE críticos em regressão e FL-01–06. Verificar provisionamento, reconciliação, PDFs, navegadores e carga. | Cada M01–M25 integralmente implementado e aceito, regressões P0/P1 resolvidas, decisões de produção ainda abertas identificadas. |
| PK-14 | Compose produtivo homologado, release, backup/restauração, decisão MinIO, auditoria externa à implementação e revisão de licença. | NT-04/10/11/12/18/21/23 e smoke de release em ambiente representativo. | Decisões D01–D07 aplicáveis ao lançamento registradas, ambiente restaurável, auditoria e retestes aprovados, autorização de implantação do proprietário. |

## Fronteiras e paralelismo

1. PK-01 consolida interfaces estáveis de usuário, autorização, transação, storage, jobs e frontend compartilhado. PK-02, PK-03 e a base PK-12 podem avançar em paralelo após a fundação; PK-12 integra dependências de cliente e catálogos quando PK-03 estiver pronto. PK-01 entrega schema mínimo de cliente e contrato de habilitação para IAM, enquanto PK-03 entrega sua administração e valida o convite inicial. O aceite integral de M02 inclui essa integração.
2. PK-05 implementa cálculo puro, versões e simulador antes do aceite de encomendas. No PK-04 entram FKs de snapshot para encomenda, integração de ajuste sem fatura e relógio inicial. PK-10 implementa e verifica destino de ajustes faturados sem reescrever o cálculo. A lógica comum de reserva de frota e custódia mínima entra no núcleo necessário do PK-04, e PK-07/PK-08 completam os respectivos domínios.
3. PK-06 e PK-08 podem andar juntos após PK-04, com propriedade de pastas e migrations coordenadas. PK-07 inicia custódia/transferência em paralelo com PK-08 após congelar o contrato de liberação, e integra expedição após romaneio funcional. PK-09 completa execução e participa dos testes integrados de fechamento de romaneio. Interfaces antecipadas têm testes de contrato e ramo produtivo fechado até integração real.
4. O front de indicadores operacionais do PK-11 pode avançar após congelar projeções de PK-09, sem fechar relatórios financeiros antes de PK-10. PK-12 pode terminar antes, mas a cobertura total de emissão de auditoria é validada em PK-13.
5. Um agente fullstack responsável por cada frente usa branch/worktree e lista de arquivos próprios. Coordenar mudanças em `DbContext`, migrations snapshot, matriz de grants, navegação comum e OpenAPI com um responsável integrador de cada vez. Gerar números de migration no merge ou reconciliar em ordem. Conflitos de regras voltam ao catálogo e decisões relevantes vão ao registro único.

## Definição de pronto

Cada aprovação exige migration limpa e possível upgrade, contratos, telas integradas aos endpoints reais, autorização por escopo e estado, registro auditável, tratamento de falha e simultaneidade, documentação atualizada e testes obrigatórios em Docker. O responsável entrega um relatório curto com commit, IDs, resultados e dependências. Codex verifica de forma independente e registra aprovado ou reprovado. Um pacote pode liberar fundações/contratos com integração posterior identificada. O módulo associado permanece em andamento até cumprir todos os testes e condições de suas dependências. Gate final de produção depende de PK-14.
