# M01 · Site institucional

Apresentar o TMS e encaminhar visitantes para documentação, código e portais.

Pacote PK-02. Navegação Site público.

## Requisitos e aceite

### RF-01-01

Publicar visão, benefícios, segmentos e fluxo demonstrativo da coleta à devolução.

Regras [RN-01-01](#rn-01-01). Telas [TL-01-01](#tl-01-01), [TL-01-02](#tl-01-02). API —.

<a id="te-01-01"></a>**TE-01-01 · ponta a ponta** — Em 360 e 1440 px, navegar até fluxo e alternar a demonstração com teclado. Todas as encomendas e destinatários exibidos são fictícios.

### RF-01-02

Publicar documentação, perguntas frequentes, licença, repositório e acessos aos dois portais.

Regras [RN-01-02](#rn-01-02). Telas [TL-01-01](#tl-01-01), [TL-01-03](#tl-01-03), [TL-01-04](#tl-01-04), [TL-01-05](#tl-01-05). API —.

<a id="te-01-02"></a>**TE-01-02 · integração com PostgreSQL/MinIO quando aplicável** — A resposta inicial HTML contém título, descrição, canonical, navegação e conteúdo principal. Sitemap inclui as rotas públicas e exclui as privadas.

## Regras de negócio

### RN-01-01

Demonstrações usam registros fictícios com indicação visível. Os segmentos iniciais são transportadoras urbanas, operadores de distribuição, varejo e comércio eletrônico.

### RN-01-02

O rodapé oferece código-fonte correspondente, licença, documentação e aviso de privacidade. O acesso aos portais leva à seleção de contexto do M02 após autenticação.

## Telas

### TL-01-01

**Apresentação** · `/`

Cabeçalho com Produto, Como funciona, Documentação e Entrar. Abertura com título, resumo, acesso aos portais e prévia realista do painel. Em seguida fluxo em cinco passos, segmentos, link para demo e rodapé.

Carregamento e acesso conteúdo estático ou acesso definido no texto da tela. Ações vinculadas conforme comportamento descrito acima.

### TL-01-02

**Demonstração interativa** · `/demonstracao`

Alternar painel, expedição, rastreamento do cliente e devolução. Mostrar navegação e dados fictícios locais somente para leitura. Incluir descrição textual da operação abaixo do painel.

Carregamento e acesso conteúdo estático ou acesso definido no texto da tela. Ações vinculadas conforme comportamento descrito acima.

### TL-01-03

**Documentação pública** · `/documentacao`

Índice por tarefa e instalação, atalhos para GitHub, licença, código correspondente e referência OpenAPI conforme ambiente. Conteúdo textual pré-renderizado.

Carregamento e acesso conteúdo estático ou acesso definido no texto da tela. Ações vinculadas conforme comportamento descrito acima.

### TL-01-04

**Perguntas e privacidade** · `/perguntas`

Acordeões semânticos sobre hospedagem, licença, portais, rastreamento e impressão. Link para o aviso público de privacidade.

Carregamento e acesso conteúdo estático ou acesso definido no texto da tela. Ações vinculadas conforme comportamento descrito acima.

### TL-01-05

**Aviso de privacidade** · `/privacidade`

Identificar controlador, finalidades, dados, retenção, destinatários e canal para direitos. Conteúdo estático da implantação, sem formulário público.

Carregamento e acesso conteúdo estático ou acesso definido no texto da tela. Ações vinculadas conforme comportamento descrito acima.
