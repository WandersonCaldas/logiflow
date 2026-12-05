# Design system e navegação

## Identidade

Identidade própria de sistema operacional logístico, com fundo claro mineral, tinta escura e verde-petróleo para ação. Marcação do produto tipográfica em `LogiFlow`, com símbolo geométrico simples de rota em duas coordenadas, reservado à marca. Priorizar divisórias de um pixel, hierarquia tipográfica, cor com significado e alinhamento; raio 4–6 px em campos e botões, 8 px em painéis. Elevação apenas em menus e diálogos. Usar um único conjunto de ícones outline de 16/20 px com nome visível na navegação. O mapa e a interface evitam dependências de tile remoto.

| Token | Valor e uso |
| --- | --- |
| canvas, surface, border | #F5F7F7, #FFFFFF, #D4DDDB para composição e divisórias; campos ativos usam borda #667C78 |
| text, muted | #152923, #455F56 em superfície clara |
| primary, hover, inverse | #006553, #00493D, #FFFFFF para ações e links primários |
| focus | #1454A3 com anel de 2 px e afastamento de 2 px, alterável em superfície escura |
| success | #1E5C3D sobre #EDF7F0 |
| warning | #754209 sobre #FFF4DE |
| danger | #A1262E sobre #FDEEF0 |
| information | #1B4C83 sobre #EDF4FC |
| spacing | Escala 4, 8, 12, 16, 24, 32, 48 e 64 px |
| tipografia | Inter auto-hospedada para interface, Instrument Serif na abertura institucional, IBM Plex Mono para códigos; fallback nativo. Fontes com licença redistribuível verificada. |
| escala | Portal 13/20 em tabelas confortáveis, 14/22 padrão, 18/26 subtítulo, 24/32 título. Site 16/26 corpo, 42–68 px título fluido e leitura até 68 caracteres de largura. |

## Casca dos portais

Desktop ≥1280 px: navegação lateral 224 px recolhível, topo 56 px com contexto, pesquisa de escopo e notificações, conteúdo de largura fluida com respiro de 24 px. A pesquisa do cabeçalho representa atalho para preenchimento/foco do filtro `q` da tela ativa, sem endpoint transversal. Contexto mostra empresa/filial no administrativo e empresa/cliente no portal. Navegação agrupa e mantém a seção ativa após abrir ficha.

| Portal | Menu → submenu |
| --- | --- |
| Administrativo | Início → Painel. Operação → Coletas, Encomendas, Importações, Impressão e Leitura, Custódia e Conciliação, Transferências, Planejamento, Romaneios, Expedição, Entregas, Ocorrências, Comprovantes, Reversa. Cadastros → Clientes, Destinatários, Entregadores, Veículos, Disponibilidade, Áreas, Serviços. Financeiro → Tarifas e Simulador, Encargos, Faturas, Recebíveis, Comissões, Políticas de comissão, Acertos. Indicadores → SLA, Relatórios. Administração → Empresa, Filiais, Depósitos, Usuários e Perfis, Configurações, Calendários, Motivos, Políticas de SLA, Auditoria e Privacidade. |
| Cliente | Início → Painel. Operações → Coletas, Encomendas, Importações, Destinatários. Acompanhamento → Ocorrências, Comprovantes, Reentregas e devoluções. Financeiro → Faturas e extrato. Relatórios. Equipe. |
| Ambos | Cabeçalho → Notificações, Processamentos, Minha conta e Trocar contexto. |

Cada grupo abre e fecha por botão nativo; breadcrumbs voltam à lista com filtros, paginação e foco preservados. Políticas de visibilidade no [documento de permissões](permissoes.md). Exibir estado da sessão em vez de dados carregados de contexto anterior. Tablet 768–1279 px usa navegação compacta e dois painéis quando couber. Mobile 320–767 px usa menu modal acessível, filtros em painel, colunas prioritárias e detalhe em tela inteira; em tabelas com rolagem, manter cabeçalho e rótulos acessíveis. Todas as ações essenciais continuam alcançáveis a 320 px e no zoom. Suportar quebra de códigos e nomes longos.

## Padrões reutilizáveis

| Componente | Contrato de comportamento |
| --- | --- |
| Cabeçalho de fila | Título, total escopado, ação primária, filtro e ajuda contextual só se necessária. Busca com debounce de 300 ms, cancelamento da requisição anterior e URL como estado de filtros, ordenação e página. |
| Tabela operacional | Semântica HTML de tabela, cabeçalho fixo onde útil, 40 px na densidade compacta, 48 px confortável, valores comparáveis alinhados, status textual. Lista do módulo define colunas e filtros. Persistir preferência de densidade por usuário no navegador sem dados operacionais. |
| Seleção em lote | Checkbox de cabeçalho seleciona só página, com indeterminado. Seleção explícita também entre páginas de mesmo filtro, mostrando contagem e até 500 IDs. Alteração de filtro/contexto limpa seleção. Prévia mostra número afetado e inconsistências. Resultados por item com download quando aplicável. |
| Ficha | Cabeçalho com referência, situação, resumo e ação disponível. Abas preservam URL quando apropriado. Cronologia mostra ocorridoEm e gravadoEm quando diferem. Linhas sensíveis seguem projeção e permissões. |
| Formulário | Label explícito, indicação de obrigatório textual, máscara que aceita colagem, resumo de erros com links e associações `aria-describedby`. Validação no servidor repete invariantes. Guardar rascunho apenas em memória. Alerta de edição perdida em saída. |
| Controles de data e dinheiro | Mostrar dd/mm/aaaa, hora local e BRL; incluir seletor e entrada por teclado. Enviar valor e fuso conforme contrato. |
| Confirmação crítica | Léxico da operação, identificação, consequências e motivo. Foco inicial em cancelar para ação irreversível. Abre com teclado, mantém foco dentro e retorna ao invocador ao fechar. |
| Feedback | Em carregamento curto preservar estrutura; após 300 ms usar skeleton ou progresso, sem saltos. Vazio inicial oferece ação se autorizada, vazio filtrado oferece limpar filtros. Falha oferece retentar e protocolo. Sucesso confirma ação no contexto. Preferir mensagem persistente para pendência crítica. |
| Pesquisa rápida de volume | Tecla `/` dentro de tela de fila/estação fora de campo de texto foca busca; `Esc` fecha painel quando seguro. Leitor funciona como teclado; entrada manual com mesma validação. Atalhos podem ser desativados. |
| Painel e gráfico | Faixa de métricas, fila de ação e comparativo temporal. Cada métrica tem definição e drill-down. Gráficos com alternativa tabular, eixos e rótulos claros; evitar cards para cada dado. |
| Impressão | Configuração e prévia, formato, seleção e confirmação de lote. Navegador imprime PDF. Marca de versão e indicação de origem. A versão acessível em HTML acompanha documentos relevantes para consulta. |

## Mensagens e acessibilidade

Tom direto em português brasileiro e verbo da ação. “Informe o CEP com 8 dígitos.”, “Volume recebido. Depósito Centro.”, “Alguém alterou a encomenda. Compare com a versão atual.” Um erro de rede inclui protocolo e caminho de retorno. Não depender de toast para erros de campo ou confirmação financeira.

Atender WCAG 2.2 AA, incluindo contraste de texto 4,5:1, 3:1 para texto grande e indicadores/gráficos pertinentes, foco visível e não coberto, alvos de ao menos 24 × 24 CSS px e preferencialmente 44 × 44 no toque, operação por teclado, alternativa a arrastar, zoom/reflow, mensagens por regiões live e autenticação compatível com colagem. Ordenação usa `aria-sort`, seleção usa estado nativo, atualização de filtros informa contagem, modais têm descrição. Animação respeita reduced motion. Testar com axe no navegador headless, NVDA ou leitor equivalente e revisão por teclado e contraste. [WCAG 2.2](https://www.w3.org/TR/WCAG22/).

## Site institucional

Usar a marca, cores e controles comuns, composição editorial e um exemplo operacional fictício renderizado com o próprio componente de tabela. Grid de 12 colunas, conteúdo até 1200 px, hero com título curto “Controle a operação, da coleta à entrega” à esquerda e recorte útil do painel de expedição à direita; CTA primário “Ver demonstração”, acesso aos portais no cabeçalho. Em seguida, fluxo horizontal de cinco passos (solicitar, organizar, expedir, entregar, conciliar), com versão linear em mobile e links para a demonstração. Mostrar benefícios associados a funcionalidades reais e quatro segmentos. Seção de open source usa licença, autodocumentação de implantação e link para GitHub. Rodapé com documentação, licença, privacidade e versão publicada. Assets e captura usam dados fictícios, textos têm semântica e imagem com alternativa descritiva. Prerender estático no mesmo build Vite, título/description/OG/canonical por página, sitemap, robots e metadados que excluem áreas de sessão e portal. Usuário autenticado recebe shell separado por rota. Páginas de erro comuns 403/404/indisponível preservam contexto e apontam saída.
