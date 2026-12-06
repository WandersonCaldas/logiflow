# Manual de uso do LogiFlow

Este manual explica como usar o LogiFlow no dia a dia. Ele cobre os dois portais: o **portal administrativo**, usado pela equipe da transportadora, e o **portal do cliente**, usado pelas empresas atendidas. Cada seção segue uma jornada de trabalho, do acesso ao fechamento financeiro.

Os menus, as abas e os botões variam conforme o perfil, a filial e o contexto ativo. Se uma opção descrita aqui não aparecer para você, peça ao administrador para conferir o seu vínculo.

## Como ler este manual

- Os nomes de menus, abas, botões e campos aparecem em **negrito**, como na tela.
- **Menu → Item** indica o grupo do menu lateral e a opção dentro dele. Exemplo: **Operação → Encomendas**.
- Os perfis-base exibidos na tela são: Administrador da empresa, Supervisor da operação, Operador logístico, Planejador, Financeiro interno, Auditor e Responsável por privacidade, no portal administrativo; Administrador do cliente, Operador do cliente, Financeiro do cliente e Leitor do cliente, no portal do cliente.
- Para conhecer o sistema, o responsável pelo ambiente pode fornecer contas de demonstração com dados fictícios. Também há uma página pública **Demonstração** que mostra exemplos de telas sem exigir conta.

## Navegação comum

- O menu lateral agrupa as telas por assunto. Use **Recolher menu** para ganhar espaço e o botão de menu para abri-lo de novo.
- O campo **Pesquisar nesta tela**, no cabeçalho, filtra a lista da tela aberta, quando ela aceita pesquisa.
- Os ícones de notificações e de **Processamentos** ficam no cabeçalho.
- O menu do seu usuário, no canto do cabeçalho, oferece **Minha conta**, **Trocar contexto** e **Sair**.
- Nas listas, use os filtros acima da tabela e clique no título de uma coluna para ordenar. Clique em um registro para abrir os detalhes.
- Nas fichas de detalhe, as ações disponíveis ficam no painel **Ações**. Quando nada pode ser feito, a tela informa "Nenhuma ação disponível para a situação atual ou para o seu perfil."

---

## 1. Acesso

### Entrar

1. Abra o endereço da instalação e clique em **Entrar**.
2. Informe **E-mail** e **Senha** e clique em **Entrar**.
3. Se a tela pedir a verificação em duas etapas, informe o **Código de verificação** de 6 dígitos do aplicativo autenticador ou um código de recuperação. Clique em **Confirmar código**. Para trocar de conta, use **Usar outra conta**.

### Configurar a verificação em duas etapas

Alguns perfis exigem um segundo fator. Nesse caso, depois de entrar, o sistema abre **Configure a verificação em duas etapas**.

1. Informe a **Senha atual** e clique em **Gerar chave**.
2. No aplicativo autenticador, leia o QR code, use o link de configuração no próprio dispositivo ou digite a **Chave de configuração**.
3. Informe o **Código do aplicativo** e clique em **Ativar verificação em duas etapas**.
4. Guarde os códigos de recuperação em local seguro. Use **Copiar códigos** e depois **Já guardei os códigos**. Cada código funciona uma única vez e não é exibido de novo.

### Selecionar e trocar o contexto

Um contexto combina a empresa, o portal e, no portal administrativo, a filial.

1. Em **Selecionar contexto**, localize o vínculo desejado.
2. No portal administrativo, escolha a **Filial** quando o seletor aparecer.
3. Clique em **Entrar** no contexto escolhido.
4. Para mudar depois, abra o menu do usuário e selecione **Trocar contexto**. Os dados carregados do contexto anterior são descartados.

Se a lista disser **Nenhum vínculo ativo.**, peça um convite ao administrador da empresa ou do cliente.

### Aceitar um convite

1. Abra o link recebido ou, na tela de entrada, clique em **Tenho um convite**.
2. Informe o **Código do convite**. O convite vale 48 horas e pode ser usado uma única vez.
3. Em **Como deseja aceitar?**, escolha:
   - **Criar meu acesso**: informe **Nome**, **Senha** e **Repetir senha** (de 12 a 128 caracteres);
   - **Já tenho conta no LogiFlow**: entre primeiro com a sua conta. O convite é vinculado à conta conectada.
4. Clique em **Aceitar convite**.
5. Depois da confirmação, clique em **Entrar** ou em **Selecionar contexto** para começar.

### Recuperar o acesso

1. Na tela de entrada, clique em **Recuperar acesso**.
2. Informe o **E-mail** e clique em **Enviar instruções**. Se o e-mail estiver cadastrado, chega um código válido por 30 minutos.
3. Se a instalação não envia e-mails, peça o código ao administrador. Ele o entrega por um canal verificado.
4. Clique em **Já tenho um código**, informe **Código**, **Nova senha** e **Repetir nova senha** e clique em **Redefinir senha**.
5. As sessões anteriores são encerradas. Volte com **Voltar para Entrar** e entre com a nova senha.

### Minha conta

Abra o menu do usuário e selecione **Minha conta**.

- **Identificação** mostra nome, e-mail e contexto atual.
- **Verificação em duas etapas**: use **Ativar** para configurar ou **Desativar** para remover. Ao desativar, informe o **Código de verificação**. As demais sessões são encerradas.
- **Senha**: informe **Senha atual**, **Nova senha** e **Repetir nova senha** e clique em **Alterar senha**.
- **Sessões**: confira os acessos abertos. Use **Encerrar** em uma sessão que não reconhecer ou **Encerrar todas as outras sessões**.
- Use **Sair** no menu do usuário ao terminar em um computador compartilhado.

### Painel

**Início → Painel** é a primeira tela de cada portal.

- No portal administrativo, o painel mostra indicadores do período e uma seção **Situação atual, independente do período**, com pendências como coletas e pedidos aguardando aceite, volumes aguardando expedição, prazos atrasados ou em risco e ocorrências abertas. Filtre por **Filial**, **Serviço** e período (**De** e **Até**). Os **Eventos recentes** aparecem abaixo.
- No portal do cliente, o painel mostra **Seus indicadores** e **Movimentações recentes**. Filtre por **Serviço** e período.
- Nos dois portais, o botão **Relatórios** abre os relatórios, quando o perfil permite.

---

## 2. Administração e cadastros

### Empresa

**Administração → Empresa** mostra razão social, nome de exibição, identificador, situação, idioma e endereço da empresa do contexto. Use **Ver filiais** para ir à lista de filiais.

### Filiais

1. Abra **Administração → Filiais** e clique em **Nova filial**.
2. Preencha **Código** (único na empresa), **Nome**, **Fuso horário**, **Calendário** e o **Endereço** (**CEP**, **UF**, **Município**, **Bairro**, **Logradouro**, **Número** e, se houver, **Complemento** e **Código IBGE**).
3. Clique em **Cadastrar filial**.
4. Para alterar, use **Editar** no registro e clique em **Salvar**.
5. Para tirar a filial de uso, use **Inativar** e confirme. **Reativar** devolve a filial à operação.

### Depósitos

1. Abra **Administração → Depósitos** e clique em **Novo depósito**.
2. Selecione a **Filial** e preencha **Código** (único na filial), **Nome**, **Área de triagem** e o **Endereço**.
3. Clique em **Cadastrar depósito**.
4. Use **Editar**, **Inativar** e **Reativar** na lista. Depois que o depósito é usado, a filial dele não muda.

### Usuários, convites e perfis

**Administração → Usuários e Perfis** tem as abas **Usuários**, **Convites** e **Perfis**.

**Convidar um usuário interno**

1. Na aba **Usuários**, clique em **Convidar usuário**.
2. Informe **E-mail**, **Perfil** e **Filiais**. O acesso a todas as filiais precisa ser escolhido de forma explícita.
3. Em **Entrega do convite**, escolha **E-mail** ou **Código para repasse manual**. O envio por e-mail depende da configuração da instalação.
4. Clique em **Enviar convite**. No repasse manual, use **Copiar código** e entregue o código à pessoa por um canal verificado. Ele não é exibido de novo.
5. Clique em **Concluir**.

**Acompanhar convites**

- Na aba **Convites**, confira a **Situação** (**Pendente**, **Aceito**, **Revogado** ou **Expirado**) e a data em **Expira em**.
- Para cancelar um convite pendente, clique em **Revogar** e confirme.

**Alterar um vínculo**

1. Na aba **Usuários**, abra o usuário na lista.
2. Em **Alterar vínculo**, ajuste o perfil e as filiais. Desmarque **Vínculo ativo** para inativar o acesso.
3. Clique em **Salvar** ou em **Descartar alterações**.

A empresa precisa manter ao menos um administrador ativo.

**Recuperação manual de acesso**

1. No vínculo, em **Recuperação manual**, clique em **Emitir código de recuperação**.
2. Confirme a identidade da pessoa fora do sistema e clique em **Emitir código**.
3. Entregue o código por um canal verificado. Ele vale 30 minutos e uma única vez.

**Perfis**

1. Na aba **Perfis**, consulte os perfis internos e as capacidades de cada um.
2. Para criar um perfil, clique em **Novo perfil**, informe **Nome**, marque as capacidades por módulo e clique em **Criar perfil**.
3. Para alterar um perfil personalizado, abra-o, ajuste e clique em **Salvar perfil**. Desmarque **Perfil ativo** para retirá-lo de uso.

Os perfis-base são modelos fixos e não podem ser alterados. Capacidades marcadas como **Sensível** exigem que você tenha a mesma capacidade. As que aparecem como **Fora da sua delegação** não podem ser concedidas por você.

### Clientes

1. Abra **Cadastros → Clientes** e clique em **Novo cliente**.
2. Em **Identificação**, informe **Código** (único na empresa), **Nome**, **CNPJ ou CPF** (opcional), **E-mail de cobrança**, **Condição de cobrança** e o endereço de cobrança. Deixe a condição vazia para seguir a política da empresa, ou escolha **No aceite da encomenda** ou **Na conclusão (desfecho)**.
3. Em **Atendimento**, marque as **Filiais autorizadas** e a **Filial padrão**.
4. Em **Portal e situação**, marque **Portal do cliente habilitado** para liberar o portal e **Cliente ativo** para receber novos pedidos.
5. Clique em **Cadastrar cliente**.
6. Se o portal foi habilitado, clique em **Convidar administrador do cliente** para emitir o primeiro acesso. Ou clique em **Concluir** e faça isso depois.

Na lista, use **Destinatários** para abrir a agenda do cliente, **Acesso** para os convites do portal, **Editar** para alterar e **Inativar** ou **Reativar** para mudar a situação. Cliente inativo continua visível para rastreamento e cobrança, mas não recebe novos pedidos.

### Acesso de clientes ao portal

1. Em **Cadastros → Clientes**, clique em **Acesso** no cliente.
2. Clique em **Emitir convite**.
3. Informe o **E-mail do administrador do cliente**, escolha a forma de entrega e confirme.
4. Acompanhe os convites na lista. Use **Cancelar convite** para invalidar um convite pendente e **Emitir novo convite** quando precisar.

O convite só pode ser emitido para um cliente ativo e com o portal habilitado. Depois do aceite, o próprio administrador do cliente cuida da equipe no portal do cliente.

### Destinatários

**No portal administrativo**

1. Abra **Cadastros → Destinatários** e escolha o **Cliente**.
2. Clique em **Novo destinatário**.
3. Em **Contato**, informe **Nome**, **Referência externa** (opcional), **Telefone** e **E-mail**.
4. Em **Endereços**, preencha o endereço, informe um **Rótulo** (por exemplo, Loja ou Depósito) e marque o **Principal**. Use **Adicionar endereço** para incluir outros.
5. Clique em **Cadastrar destinatário**.

Endereços já salvos não são excluídos: desmarque **Ativo** no endereço para preservar o histórico dos pedidos. Para tirar um destinatário de uso, use **Inativar** na lista.

**No portal do cliente**

Em **Cadastros → Destinatários**, o cliente mantém a própria agenda com os mesmos passos.

### Serviços

1. Abra **Cadastros → Serviços** e clique em **Novo serviço**.
2. Preencha as seções:
   - **Elegibilidade**: **Código**, **Nome**, **Tipo** (**Coleta**, **Entrega** ou **Coleta e entrega**) e **Serviço ativo nesta versão**;
   - **Restrições**: **Peso máximo por volume (kg)**, **Peso máximo da remessa (kg)**, **Cubagem máxima por volume (m³)**, **Quantidade máxima de volumes** e **Contato do destinatário obrigatório**;
   - **Prazos**: **Política de SLA**, **Tentativas máximas** e **Vigência a partir de**;
   - **Evidências**: marque as **Evidências aceitas na conclusão** (**Assinatura**, **Foto**, **Documento do recebedor**, **Registro manual**).
3. Clique em **Publicar versão**.

Cada alteração publica uma nova versão com vigência. Na lista, use **Versões** para ver o histórico, **Nova versão** para mudar o serviço e **Ajustar** para corrigir uma versão ainda prevista. Pedidos existentes mantêm a versão aplicada. Para descontinuar um serviço, publique uma versão inativa.

### Áreas de cobertura

1. Abra **Cadastros → Áreas** e clique em **Nova faixa**.
2. Escolha a **Filial** e informe **UF**, **Município**, **CEP inicial** e **CEP final**. Marque **Faixa ativa**.
3. Confira o aviso de sobreposição. Faixas sobrepostas são permitidas, e a menor vence. Faixas de mesmo tamanho aparecem como **Empate** e precisam ser ajustadas.
4. Clique em **Cadastrar faixa**.

Para testar um endereço sem criar pedido, clique em **Consultar cobertura**, preencha os dados e clique em **Consultar elegibilidade**. O resultado mostra **Elegível.**, **Não elegível.** ou **Exceção de cobertura disponível.**, com serviços alternativos quando houver.

No portal do cliente, a mesma consulta fica em **Cadastros → Cobertura**, junto da lista de **Serviços disponíveis**.

### Configurações, calendários, motivos e prazos de SLA

**Administração → Configurações** tem as abas **Operação**, **Calendários**, **Motivos** e **Prazos de SLA**.

**Parâmetros da operação**

1. Na aba **Operação**, confira a versão vigente e os grupos **Operação**, **Financeiro** e **Roteirização**.
2. Para mudar, clique em **Publicar nova versão**, altere os parâmetros (por exemplo, **Permitir exceção de cobertura**, **Prazo para pedir reentrega**, **Tentativas extras**, **Condição de cobrança padrão**, **Velocidade média**, **Tempo padrão por parada**), informe **Vigência a partir de** e o motivo e clique em **Publicar versão**.

**Calendários**

1. Na aba **Calendários**, clique em **Novo calendário**.
2. Informe **Código** e **Nome**. Em **Janelas de funcionamento**, use **Adicionar janela** para cada dia e horário.
3. Para feriados, informe a **Data do feriado** e clique em **Adicionar feriado**.
4. Informe **Vigência a partir de** e clique em **Publicar versão**.

Na lista, use **Nova versão** ou **Ajustar**. Prazos já calculados não mudam.

**Motivos**

1. Na aba **Motivos**, clique em **Novo motivo**.
2. Informe **Código** (não muda depois), **Categoria**, **Severidade** e **Descrição interna**.
3. Marque, se for o caso, **Visível para o cliente** (e preencha **Texto para o cliente**), **Exige evidência**, **Bloqueia o avanço da operação** e **Motivo ativo**.
4. Clique em **Cadastrar motivo**. Para alterar, use **Editar**, informe o **Motivo da alteração** e clique em **Publicar revisão**.

Os motivos alimentam coletas sem sucesso, tentativas de entrega, ocorrências, devoluções, custódia e pausas de SLA, conforme a categoria.

**Prazos de SLA**

1. Na aba **Prazos de SLA**, clique em **Nova política**.
2. Informe **Código**, **Calendário**, **Prazo (minutos)**, **Contagem** (**Horas úteis do calendário** ou **Tempo corrido**) e **Alerta antes do fim (minutos)**.
3. Marque os **Motivos que pausam o prazo** e informe **Vigência a partir de**.
4. Clique em **Publicar nova versão**. Publicar não recalcula o histórico.

### Entregadores

1. Abra **Cadastros → Entregadores** e clique em **Novo entregador**.
2. Informe **Código**, **Nome**, **Telefone** no formato internacional e as **Filiais de atuação**. Marque **Entregador ativo**.
3. Clique em **Cadastrar entregador**.

Use **Disponibilidade** na lista para abrir a agenda do entregador. Entregador inativo não recebe novas atribuições.

### Veículos

1. Abra **Cadastros → Veículos** e clique em **Novo veículo**.
2. Escolha a **Filial** e informe **Código**, **Categoria** e **Placa**.
3. Em **Capacidade**, informe **Peso (kg)**, **Cubagem (m³)** e **Volumes**. A carga só cabe se os três couberem ao mesmo tempo.
4. Marque **Veículo ativo** e clique em **Cadastrar veículo**.

Veículo com agenda não muda de filial. Veículo inativo não entra em novas rotas.

### Disponibilidade

1. Abra **Cadastros → Disponibilidade** e clique em **Nova janela**.
2. Em **Recurso**, escolha o entregador ou o veículo e a filial.
3. Informe **Início: data**, **Início: hora**, **Fim: data** e **Fim: hora**.
4. Escolha o tipo **Disponível** ou **Bloqueio**. O bloqueio exige motivo e prevalece sobre a disponibilidade no mesmo intervalo.
5. Clique em **Registrar janela**.

Alterne entre as visualizações **Semana** e **Tabela** e navegue com **Semana anterior** e **Próxima semana**. Recurso ativo sem janela registrada fica indisponível para rotas. Antes de bloquear um recurso já reservado, replaneje a rota afetada.

### Equipe do cliente (portal do cliente)

**Conta da empresa → Equipe** tem as abas **Membros** e **Convites**.

1. Clique em **Convidar pessoa**.
2. Informe **E-mail** e **Perfil** e escolha a forma de entrega.
3. Clique em **Enviar convite** e, no repasse manual, copie o código. Depois clique em **Concluir**.
4. Para alterar um membro, abra-o na lista, ajuste o perfil ou desmarque **Membro ativo** e clique em **Salvar**.
5. Para ajudar alguém sem acesso, use **Emitir código de recuperação** e confirme com **Emitir código**, após conferir a identidade da pessoa.
6. Na aba **Convites**, use **Revogar** para cancelar um convite pendente.

O cliente precisa manter ao menos um administrador ativo.

---

## 3. Tarifas e simulador

### Tabelas de preço

1. Abra **Financeiro → Tarifas** e clique em **Nova tabela**.
2. Em **Escopo e vigência**, informe **Nome**, **Serviço**, **Filial**, **Cliente** e **Área**. Deixe filial, cliente ou área em branco para uma tabela geral. Informe **Fator volumétrico (kg/m³)**, **Início da vigência** e, se quiser, **Fim da vigência**.
3. Em **Faixas de peso**, informe para cada faixa **Até (kg, exclusivo)**, **Frete base (R$)**, **Mínimo (R$)**, **Franquia (kg)** e **Valor por kg excedente (R$)**. Use **Adicionar faixa**. Marque **Sem limite superior** na última.
4. Em extras, use **Adicionar extra** e informe **Código**, **Descrição** e **Valor (R$)**. Valor negativo é desconto.
5. Clique em **Salvar rascunho**. O rascunho ainda não vale.
6. Revise com **Detalhes** e clique em **Publicar**. Em **Publicar versão da tabela**, informe o motivo e confirme com **Publicar**.

Vale a tabela publicada mais específica na data do aceite. Preços já aceitos não mudam. Para mudar uma tabela publicada, use **Nova versão**. Os filtros de situação são **Rascunho**, **Prevista**, **Vigente** e **Expirada**.

### Simulador de preço

1. Abra **Financeiro → Simulador**.
2. Escolha **Serviço**, **Cliente**, **Filial** e, se quiser, **Área (opcional)**.
3. Para cada volume, informe **Peso (kg)**, **Compr. (cm)**, **Largura (cm)** e **Altura (cm)**. Use **Adicionar volume**.
4. Informe **Códigos de extras (opcional)** separados por vírgula.
5. Clique em **Simular preço**. O **Resultado da simulação** mostra a tabela aplicada, a faixa, os pesos real, cubado e faturável e os componentes do total.

Nada é gravado. Se aparecer **Sem tabela de preço.**, publique uma tabela em **Financeiro → Tarifas**.

### Ajustar o preço de uma encomenda aceita

1. No **Simulador**, em **Ajuste de preço por encomenda**, informe a **Encomenda (identificador)** e clique em **Consultar preço**.
2. Confira **Preço aceito**, **Ajustes** e **Total atual**.
3. Informe **Valor do ajuste (R$)** (negativo para desconto) e o **Motivo** e clique em **Registrar ajuste**.

O preço capturado não muda: o ajuste gera um lançamento separado. Encomendas já faturadas são ajustadas pela fatura.

---

## 4. Coletas e encomendas

### Situações

- Coleta: **Solicitada**, **Agendada**, **Atribuída**, **Coletada**, **Insucesso** e **Cancelada**.
- Encomenda: **Solicitada**, **Aceita**, **Em operação**, **Entregue**, **Concluída parcialmente**, **Devolvida** e **Cancelada**.
- Posse do volume: **Sem posse**, **No depósito**, **Com entregador**, **Em transferência**, **Entregue**, **Devolvido** e **Extraviado**.

### Criar uma encomenda (portal administrativo)

1. Abra **Operação → Encomendas** e clique em **Nova encomenda**.
2. Escolha o **Cliente**, a **Filial comercial** e o **Serviço**.
3. Informe a **Referência** (o número do pedido, única por cliente).
4. Preencha **Remetente** e **Destinatário**: **Nome**, **Telefone**, **E-mail** e endereço.
5. Em **Volumes**, informe peso e medidas. Use **Adicionar volume** ou **Repetir o último**.
6. Se necessário, marque **Informar janela de entrega desejada** e preencha a **Janela de entrega**. Informe **Extras (opcional)**.
7. Clique em **Registrar encomenda**. O pedido fica **Solicitada** até o aceite.

### Criar um pedido (portal do cliente)

1. Abra **Operação → Pedidos** e clique em **Novo pedido**.
2. Preencha **Referência**, **Serviço**, **Remetente**, **Destinatário**, volumes e, se quiser, a janela de entrega.
3. Clique em **Enviar pedido**. A tela mostra o código de rastreio.

A transportadora confirma a cobertura, o prazo e o preço no aceite. Para enviar muitos pedidos de uma vez, use a importação (seção 5).

### Aceitar, alterar e cancelar encomendas

1. Abra a encomenda em **Operação → Encomendas**.
2. Em **Ações**, clique em **Aceitar encomenda**. Confira o preço calculado pela tabela vigente.
3. Se o endereço estiver fora da área e a empresa permitir, marque **Registrar exceção de cobertura** e informe o motivo, o **Prazo combinado** e o preço explícito.
4. Clique em **Aceitar e capturar preço**. O preço não muda depois.

- **Alterar pedido** só aparece antes do aceite. Salve com **Salvar alterações**.
- **Cancelar encomenda** invalida reservas e documentos vigentes. Com volume já em posse, o cancelamento é recusado.
- No portal do cliente, **Cancelar pedido** só funciona antes do aceite. Depois disso, peça à transportadora.

A ficha da encomenda tem as abas **Eventos**, **Documentos** e **Preço** e mostra **Resumo**, **Remetente**, **Destinatário** e a coleta vinculada. Use **Imprimir ficha** para uma versão em papel e **Execução da entrega** para ir à entrega.

### Etiquetas e minutas

1. Na encomenda aceita, clique em **Emitir etiquetas** ou **Emitir minuta**.
2. Confirme com **Emitir**. As etiquetas saem em 100 × 150 mm e a minuta em A4.
3. Na aba **Documentos**, clique em **Baixar PDF**.
4. Para corrigir um documento, emita de novo e marque **Gerar nova revisão (corrige o documento e substitui a via vigente)**, com o motivo. Sem essa marca, a reimpressão devolve o mesmo documento.

Se aparecer **Emissão com pendências.**, confira os itens em **Processamentos**. Cada volume precisa de etiqueta vigente antes do recolhimento.

### Coletas (portal administrativo)

**Solicitar**

1. Abra **Operação → Coletas** e clique em **Nova coleta**.
2. Informe **Referência**, **Cliente**, **Filial**, **Serviço**, **Volumes previstos**, a **Janela de coleta**, a **Origem** e **Observações**.
3. Clique em **Solicitar coleta**.

**Aceitar e agendar**

1. Abra a coleta e clique em **Aceitar e agendar**.
2. Informe a **Janela agendada**. Ela precisa caber no calendário da filial e começar no futuro.
3. Clique em **Aceitar e agendar**. A cobertura é conferida nesse momento.

**Atribuir**

1. Clique em **Atribuir entregador e veículo**.
2. Escolha **Entregador**, **Veículo** e o **Período reservado**.
3. Clique em **Atribuir e reservar**. Para trocar depois, use **Reatribuir**.

**Registrar o recolhimento**

1. Clique em **Registrar recolhimento**.
2. Marque as encomendas recolhidas ou use **Marcar todos**.
3. Informe o **Momento do recolhimento** e, se a contagem divergir, o **Motivo da divergência**.
4. Clique em **Registrar recolhimento**. A posse passa ao entregador.

**Outras ações**

- **Registrar insucesso**: informe **Código do motivo** e o momento. Depois reagende a coleta.
- **Reagendar**: informe a **Nova janela** e o **Motivo**. A atribuição atual é desfeita.
- **Cancelar coleta**: libera as reservas. Coletas já recolhidas não podem ser canceladas.

### Coletas (portal do cliente)

1. Abra **Operação → Coletas** e clique em **Solicitar coleta**.
2. Informe a **Referência**, escolha o **Serviço** e preencha **Local de coleta**, **Janela para retirada**, **Volumes previstos** e **Observações**.
3. Clique em **Solicitar coleta**.
4. Acompanhe o agendamento na ficha. **Cancelar coleta** só funciona antes do agendamento.

### Rastreamento

- No portal administrativo, a lista de encomendas aceita a pesquisa por pedido, rastreio ou código de volume.
- Em **Operação → Leitura de volumes**, leia a etiqueta com o leitor ou digite o código e clique em **Consultar**. O resultado mostra o volume, a posse e o link **Abrir encomenda**. As **Leituras recentes** ficam na lateral.
- No portal do cliente, abra o pedido em **Operação → Pedidos**. A ficha mostra **Rastreio**, **Andamento** e **Rastreamento**. Use **Imprimir comprovante** para uma via do pedido.

---

## 5. Importação de pedidos

### Portal administrativo

1. Abra **Operação → Importações**.
2. Em **Nova importação**, escolha o **Tipo** (**Encomendas** ou **Coletas**), o **Cliente** e a **Filial**.
3. Baixe o **Modelo XLSX** ou o **Modelo CSV** e preencha.
4. Clique em **Selecionar arquivo**, escolha o arquivo preenchido e clique em **Enviar e validar**.

### Portal do cliente

1. Abra **Operação → Importar**.
2. Em **Importar planilha**, responda **O que você vai importar?**.
3. Baixe o modelo, preencha e salve como XLSX ou CSV (UTF-8, separado por ponto e vírgula).
4. Selecione o arquivo e clique em **Enviar e validar**.

**Como preencher o modelo**

- Mantenha os nomes das colunas. A ordem pode mudar.
- Para uma encomenda com vários volumes, repita a referência em uma linha por volume, com índices 1, 2, 3.
- Os dados de remetente e destinatário devem ser iguais em todas as linhas do mesmo pedido.
- Use datas com fuso, por exemplo 2026-12-10T08:00:00-03:00. Decimais aceitam vírgula ou ponto.

### Conferir e aplicar

1. Abra a importação no histórico. A situação passa por **Recebido**, **Validando** e **Pronto para aplicar** ou **Com erros**.
2. Confira o **Resumo**: **Linhas**, **Válidas**, **Com erro**, **Aplicadas**, **Falharam** e **Ignoradas**.
3. Na tabela, veja os erros por **Linha**, **Campo**, **Valor** e **Mensagem**. Filtre pelo resultado.
4. Em **Ações**:
   - **Aplicar tudo**, quando todas as linhas são válidas;
   - **Aplicar somente válidas**, para ignorar as linhas com erro;
   - **Retentar falhas temporárias**, se algo falhou por instabilidade;
   - **Baixar erros (CSV)**, para corrigir o arquivo.
5. Confirme. A tela se atualiza sozinha até a situação **Concluído** ou **Parcial**.

A validação não cria pedidos. Repetir a aplicação não duplica pedidos já criados. Para corrigir linhas com erro, envie um novo arquivo.

---

## 6. Custódia, expedição, conciliação e transferências

### Posição de custódia

**Operação → Custódia** mostra quem detém cada volume agora: depósito, entregador ou transferência.

- Filtre por **Filial**, **Depósito**, **Situação** e **Bloqueio**, ou pesquise pelo início do código do volume.
- Abra um volume para ver o **Extrato de movimentações**.
- Para triar vários volumes, marque-os, clique em **Triar selecionados**, informe **Posição de triagem** e **Momento da triagem** e clique em **Enviar lote**.

### Estação de leitura (recebimento e triagem)

1. Em **Operação → Custódia**, clique em **Estação de leitura**.
2. Escolha o **Depósito** e a **Operação**: **Recebimento**, **Triagem** ou **Conciliação física**.
3. Na triagem, informe a **Posição de triagem** (rua, box ou rota de saída).
4. Se quiser conferir faltantes, cole os códigos em **Lista esperada (opcional)**.
5. Leia cada etiqueta. O leitor envia o código seguido de Enter. Também é possível digitar e clicar em **Adicionar leitura**.
6. Para um volume danificado, use **Próxima leitura com avaria** antes de ler. O volume fica bloqueado para tratativa.
7. Confira o **Resultado por código**: **Aplicado**, **Com pendência** ou **Recusado**.

### Corrigir um movimento

1. Abra o volume em **Operação → Custódia**.
2. No último movimento local, clique em **Compensar**.
3. Informe **Momento da compensação**, **Motivo** e **Evidência** e clique em **Registrar compensação**.

O movimento original continua no extrato, marcado como **Compensado**.

### Conciliação física

1. Na **Estação de leitura**, escolha a operação **Conciliação física** e o depósito.
2. Leia todos os volumes presentes.
3. Informe o **Momento da contagem** e clique em **Encerrar e confrontar**.
4. Em **Operação → Custódia**, clique em **Conciliações** para ver as sessões. Divergências bloqueiam os volumes.
5. Abra a sessão. Em **Confronto por código**, escolha a tratativa de cada item (por exemplo, **Aceitar a contagem**, **Manter bloqueado** ou **Liberar o bloqueio**), informe o **Motivo da tratativa** e clique em **Registrar tratativa**.

A tratativa das divergências é feita por supervisor.

### Expedição (conferência de saída)

1. Abra **Operação → Expedição**. Em **Romaneios fechados aguardando saída**, clique em **Abrir expedição** ou marque vários e clique em **Abrir selecionadas**.
2. Na expedição, em **Leitura da carga**, leia todos os volumes que vão no veículo.
3. Clique em **Conferir leituras**. As divergências aparecem por volume.
4. Com conferência exata, clique em **Liberar saída**, informe o **Momento da saída** e confirme com **Liberar**. Os volumes passam ao entregador e o romaneio entra em execução.
5. Para desistir, use **Cancelar abertura**. Os volumes continuam no depósito.

Use **Continuar conferência** para retomar uma expedição já aberta.

### Transferências entre depósitos

**Criar**

1. Abra **Operação → Transferências** e clique em **Nova transferência**.
2. Escolha **Depósito de origem**, **Depósito de destino** e **Responsável**.
3. Marque os volumes ou use **Ler código para incluir**.
4. Clique em **Criar transferência**. Os volumes ficam reservados.

**Embarcar e receber**

1. Na transferência, clique em **Embarcar**, leia todos os volumes, informe o **Momento do embarque** e clique em **Confirmar embarque**. A leitura precisa ser exata. A relação A4 é emitida.
2. Use **Imprimir relação** para a via em papel.
3. No destino, clique em **Receber chegada**, leia os volumes, informe o **Momento da chegada** e clique em **Registrar chegada**.
4. Se faltar volume, clique em **Tratar faltantes**, escolha os volumes e clique em **Manter bloqueados e encerrar**.

**Cancelar transferência** libera a reserva antes do embarque.

---

## 7. Planejamento de rotas e romaneios

### Propor rotas automaticamente

1. Abra **Operação → Rotas** e filtre pela **Filial** e pela **Data**. Confira a **Demanda da filial** e os **Recursos da filial**.
2. Clique em **Propor rotas**.
3. Escolha o **Depósito de saída e retorno**, o **Início da jornada** e o **Fim da jornada**.
4. Em **Recursos (entregador e veículo)**, use **Adicionar recurso** para cada par.
5. Marque as paradas candidatas e clique em **Gerar proposta**.
6. Na **Proposta de rotas**, revise cada rota e as recusas. Marque **Aplicar esta rota como rascunho** nas que quiser e clique em **Aplicar**.

A proposta não reserva nada até ser aplicada e publicada.

### Montar ou ajustar uma rota

1. Clique em **Nova rota** ou abra uma rota existente.
2. Em **Recursos e jornada**, escolha filial, entregador, veículo, depósito de saída, depósito de retorno e horários. Use **Adicionar pausa** se necessário.
3. Clique em **Adicionar parada** e escolha o **Tipo de parada**: **Entrega (encomenda aceita)**, **Coleta (agendada)** ou **Retorno ao depósito**.
4. Ordene com **Subir** e **Descer** e use **Remover** para tirar uma parada.
5. Clique em **Criar rascunho** ou **Salvar rascunho**. O **Resumo** mostra tempo total, retorno e picos de peso e de volumes.
6. Clique em **Validar** e corrija o que a **Validação** apontar.
7. Clique em **Publicar** e confirme com **Publicar e reservar**. Entregador, veículo e volumes ficam reservados.

- **Despublicar** libera as reservas. Após a saída, a despublicação é recusada.
- **Arquivar** tira um rascunho do planejamento ativo e não pode ser desfeito.

### Romaneios

1. Na rota publicada, clique em **Criar romaneio**.
2. Em **Operação → Romaneios**, abra o romaneio e confira a **Sequência de paradas** e os volumes.
3. Clique em **Fechar e gerar PDF** e confirme. O romaneio fechado libera a expedição.
4. Baixe o documento com **Baixar PDF**. As revisões anteriores ficam em **Revisões**.
5. Para corrigir um romaneio fechado, use **Reabrir**, ajuste a rota e feche de novo.
6. Depois da operação, clique em **Encerrar romaneio**, informe o **Momento do encerramento** e as **Observações** e confirme com **Encerrar**.

O encerramento exige que nenhum volume continue com o entregador: registre a entrega ou receba-o de volta no depósito.

Para imprimir vários romaneios, marque-os na lista, clique em **Imprimir selecionados** e depois em **Baixar PDF do lote**.

---

## 8. Entregas, ocorrências, comprovantes e reversa

### Registrar uma entrega

1. Abra **Operação → Entregas**. Filtre por situação (por exemplo, **Pendentes**), **Filial**, cliente ou **Entregador**.
2. Abra a entrega e clique em **Registrar entrega**.
3. Marque os **Volumes entregues** e informe o **Momento da entrega**.
4. Escolha o **Comprovante validado** ou clique em **Novo comprovante** para criar um.
5. Sem parada em execução, informe o **Motivo da entrega direta**. Esse registro exige supervisão.
6. Clique em **Registrar entrega**. Com parte dos volumes, a entrega fica parcial.

### Registrar uma tentativa sem sucesso

1. Na entrega, clique em **Registrar insucesso**.
2. Marque os **Volumes da tentativa** e informe o momento, o **Motivo**, as **Evidências (obrigatórias)** e as **Observações internas**.
3. Clique em **Registrar insucesso**. O sistema abre ou atualiza uma ocorrência.

Ao atingir o limite de tentativas, novas tentativas são recusadas até a decisão de reentrega ou devolução. Para corrigir um registro, use **Compensar** na tentativa, informe a evidência e clique em **Registrar compensação**.

### Comprovantes

**Criar**

1. Na entrega, clique em **Novo comprovante**.
2. Informe **Tipo** (**Entrega** ou **Devolução**), **Recebedor**, **Relação com o destinatário** e **Método** (**Assinatura**, **Foto**, **Documento do recebedor** ou **Registro manual**).
3. Anexe os arquivos com **Selecionar arquivo**. A **Observação interna** não aparece para o cliente.
4. Clique em **Salvar e validar** ou **Salvar rascunho**.

**Tratar**

1. Abra **Operação → Comprovantes** e o comprovante desejado.
2. Use **Validar** depois da verificação dos arquivos.
3. Use **Publicar ao cliente** para liberar o comprovante no portal do cliente.
4. Use **Baixar PDF interno** para a via interna.
5. Para corrigir, use **Substituir por nova revisão**, escolha a **Nova revisão validada** e clique em **Substituir**.
6. **Invalidar** só vale para comprovantes ainda não vinculados ou publicados.

No portal do cliente, **Operação → Comprovantes** lista os comprovantes publicados. Use **Baixar** para obter o PDF.

### Ocorrências

**Abrir**

1. Na entrega, clique em **Abrir ocorrência**.
2. Marque os **Volumes afetados** e informe motivo, momento, observações internas e evidências.
3. Clique em **Abrir ocorrência**.

**Tratar**

Em **Operação → Ocorrências**, abra a ocorrência e use as ações:

- **Assumir análise**, para se tornar responsável;
- **Publicar ao cliente**, com a **Mensagem ao cliente** (não inclua dados internos);
- **Aguardar cliente**, quando depender de resposta do cliente;
- **Resolver ocorrência**, com a **Resolução**;
- **Reabrir ocorrência**, se o problema voltar.

**Correção de endereço**

1. Na ocorrência, clique em **Solicitar correção de endereço**, informe o **Novo endereço** e clique em **Registrar correção**.
2. Quem decide clica em **Decidir correção**, escolhe **Aprovar** ou **Recusar**, confirma a ciência sobre o possível ajuste de preço, informa o **Motivo da decisão** e clica em **Aprovar correção** ou **Recusar correção**.

**No portal do cliente**

- **Operação → Ocorrências** lista as ocorrências publicadas. Use o filtro **Requer minha ação** para ver o que depende de você.
- Abra a ocorrência para ler a **Mensagem da transportadora** e use **Abrir pedido**.
- No pedido, o painel **Entrega e comprovantes** oferece **Corrigir endereço**. Informe o **Novo endereço** e clique em **Enviar correção**. A transportadora analisa a alteração, que pode gerar ajuste de preço.

### Reentrega, devolução e perda

**Solicitar (portal administrativo)**

Na entrega, em **Ações**:

- **Solicitar reentrega**: exige tentativa sem sucesso anterior. Informe o motivo e, se quiser, marque **Sugerir janela**.
- **Solicitar devolução**: marque os **Volumes a devolver**, informe o **Destino da devolução**, o motivo e a evidência.
- **Propor perda**: marque os **Volumes extraviados** e anexe a **Evidência (obrigatória)**. A perda precisa da aprovação de outra pessoa.

**Tratar**

Em **Operação → Reversa**, abra a tratativa e use as ações:

1. **Decidir**: escolha **Aprovar** ou **Recusar**. Na aprovação, informe **Tentativas adicionais**, **Cobrança adicional (R$)** e, se quiser, marque **Programar agora com nova janela**.
2. **Programar reentrega**: informe a **Nova janela** e clique em **Programar**. Os volumes precisam estar no depósito. A reentrega fica disponível para o planejamento de rotas.
3. **Confirmar devolução**: marque os **Volumes devolvidos**, escolha o **Comprovante de devolução** ou use **Novo comprovante de devolução** e confirme.
4. **Aprovar perda**: feito por outra pessoa, diferente de quem propôs.
5. **Compensar devolução**: desfaz uma devolução registrada por engano.
6. **Cancelar tratativa**: libera os volumes. Tratativas em execução não podem ser canceladas.

**No portal do cliente**

1. Abra **Operação → Reentregas** e clique em **Solicitar reentrega**. Também é possível pedir pelo painel **Entrega e comprovantes** do pedido.
2. Escolha o **Pedido selecionado**. Todos os volumes com tentativa sem sucesso entram na reentrega.
3. Se quiser, marque **Sugerir uma janela de entrega** e preencha a **Janela sugerida**.
4. Clique em **Solicitar reentrega**. A transportadora confirma a nova janela.

A reentrega pode ser pedida por até 48 horas após uma tentativa sem sucesso. Acompanhe reentregas e devoluções na mesma lista.

---

## 9. Financeiro e comissões

### Encargos

**Financeiro → Encargos** lista fretes, coletas, reentregas, devoluções e ajustes gerados pela operação. Filtre por situação, cliente, tipo e **Filial**. Use **Reavaliar encargos** para atualizar os encargos prontos para faturar e **Ver fatura** para abrir a fatura de um encargo já faturado.

### Faturas

**Criar e emitir**

1. Abra **Financeiro → Faturas** e clique em **Nova fatura**.
2. Escolha o cliente e a filial e informe **Competência: início**, **Competência: fim** e **Vencimento**.
3. Em **Encargos da fatura**, marque os encargos e clique em **Criar rascunho**. Os encargos ficam reservados.
4. Na fatura, ajuste com **Editar rascunho** e **Salvar rascunho**, se precisar.
5. Clique em **Emitir fatura** e confirme com **Emitir**. Número e PDF passam a ser definitivos.
6. Use **Baixar PDF** quando o arquivo estiver pronto.

**Descartar rascunho** devolve os encargos para outra fatura.

**Registrar um recebimento**

1. Na fatura emitida, clique em **Registrar recebimento**.
2. Informe **Valor (R$)**, **Pago em**, **Forma**, **Referência externa** e, se tiver, o **Comprovante (opcional)**.
3. Clique em **Registrar recebimento**. O saldo é atualizado.

**Estornos, ajustes e cancelamento**

1. Para estornar um recebimento, clique em **Estornar**, informe **Valor do estorno (R$)** e o motivo e clique em **Propor estorno**.
2. Para ajustar ou cancelar a fatura, clique em **Propor ajuste ou cancelamento** e escolha **Crédito (reduz o saldo)**, **Débito (aumenta o saldo)** ou **Cancelamento da fatura**.
3. Outra pessoa abre **Propostas aguardando decisão**, clica em **Decidir**, escolhe **Aprovar** ou **Recusar**, informa o **Motivo da decisão** e clica em **Registrar decisão**.

Quem propôs não pode aprovar, mas pode recusar. O cancelamento aprovado libera os encargos para nova cobrança e preserva número e PDF originais.

### Contas a receber

**Financeiro → Contas a receber** mostra o saldo em aberto por cliente e filial, separando vencido e a vencer. Filtre por **Com vencidas** ou **Somente a vencer** e use **Ver faturas** para abrir as faturas do cliente.

### Políticas de comissão

1. Abra **Financeiro → Políticas de comissão** e clique em **Nova versão**.
2. Escolha a filial e o entregador. Deixe em branco para uma regra geral.
3. Informe o evento, a base (**Por encomenda** ou **Por volume**) e o modo (**Valor fixo** ou **Percentual do frete**), com **Valor (R$)** ou **Percentual (%)**.
4. Marque **Incluir extras do frete na base**, se for o caso, e informe **Início da vigência** e **Fim da vigência**.
5. Clique em **Criar versão**.

A regra mais específica vigente na data do desfecho calcula a comissão. Na lista, use **Editar** ou **Encerrar**.

### Comissões

- **Financeiro → Comissões** lista um lançamento por desfecho elegível e entregador.
- Para testar uma regra, clique em **Simular**, informe **Data do evento**, **Base (frete, R$)** e **Unidades** e clique em **Simular**. Nada é gravado.
- Para corrigir um lançamento, clique em **Compensar**, informe **Valor a compensar (R$)** e o motivo e confirme com **Compensar**. A compensação entra no próximo acerto do entregador.

### Acertos

1. Abra **Financeiro → Acertos** e clique em **Novo acerto**.
2. Escolha a filial, o entregador e o período (**Período: início** e **Período: fim**). Marque os **Lançamentos elegíveis** e clique em **Abrir acerto**.
3. No acerto, clique em **Fechar acerto** e confirme com **Fechar**.
4. Outra pessoa clica em **Aprovar acerto** e confirma com **Aprovar**.
5. Clique em **Registrar pagamento**, informe **Pago em**, **Forma**, **Referência externa** e **Comprovante (opcional)** e confirme.

**Descartar rascunho** devolve os lançamentos para outro acerto. Total negativo é transportado como saldo para o próximo acerto.

### Visão do cliente

1. No portal do cliente, abra **Financeiro → Faturas e extrato**.
2. Na aba **Faturas**, confira número, competência, vencimento, total, saldo e situação. Use o filtro **Vencidas**.
3. Abra uma fatura para ver os **Itens**, os **Recebimentos e ajustes** e o saldo. Use **Baixar PDF**.
4. Na aba **Extrato**, veja emissões, recebimentos e ajustes aprovados em ordem cronológica.

---

## 10. SLA, painéis e relatórios

### Acompanhar prazos

1. Abra **Indicadores → Prazos (SLA)**. Atrasados e em risco aparecem primeiro.
2. Pesquise por rastreio ou referência e filtre por situação (**No prazo**, **Em risco**, **Atrasado**, **Pausado**, **Concluído** ou **Cancelado**), tipo e filial.
3. Para suspender um prazo, clique em **Pausar**, informe o **Código do motivo** e a **Justificativa** e confirme com **Pausar**. Só os motivos permitidos pela política do prazo são aceitos.
4. Para voltar a contar, clique em **Retomar** e confirme com **Retomar**.

O prazo original é fixado no aceite. O prazo efetivo considera as pausas autorizadas.

### Painéis

Veja a seção **Painel**, em Acesso. Os indicadores respeitam o período e os filtros escolhidos.

### Relatórios e exportação

1. Abra **Indicadores → Relatórios** no portal administrativo ou **Operação → Relatórios** no portal do cliente.
2. Escolha o tipo de relatório disponível para o seu perfil, por exemplo **Coletas**, **Entregas**, **Custódia**, **Ocorrências**, **SLA**, **Faturamento** ou **Comissões**.
3. Ajuste o período (**De** e **Até**) e os filtros, como **Situação**, **Filial**, **Cliente**, **Serviço**, **Tipo** e **Data de corte**.
4. Em **Formato**, escolha **CSV (;)** ou **Planilha XLSX** e clique em **Exportar**.
5. Acompanhe com **Ver processamento** ou em **Processamentos**. Quando o arquivo estiver pronto, clique em **Baixar**.

Os arquivos ficam disponíveis por 7 dias.

---

## 11. Auditoria e privacidade

### Trilha de auditoria

1. Abra **Administração → Auditoria**.
2. Filtre por período (**De** e **Até**), **Filial**, **Recurso**, **Ação** e **Correlação**.
3. Clique em um registro para ver o detalhe: resultado (**Sucesso**, **Negado** ou **Falhou**), ator, recurso, motivo e as alterações de campo. Dados pessoais aparecem parcialmente e segredos nunca são exibidos.
4. Para levar os registros, clique em **Exportar**. O arquivo é gerado em segundo plano e fica em **Processamentos**.

### Solicitações de titulares de dados

**Registrar**

1. Abra **Administração → Privacidade** e clique em **Registrar solicitação**.
2. Escolha o **Tipo**: **Acesso**, **Correção**, **Portabilidade**, **Bloqueio** ou **Eliminação (anonimização)**.
3. Informe a **Referência do titular** (e-mail ou documento informado; fica cifrada e é exibida mascarada), o **Canal**, o **Cliente (opcional)**, o **Prazo** e o **Motivo**.
4. Clique em **Registrar**.

A identidade do titular é verificada fora do sistema. Filtre a lista por situação, tipo e data de recebimento.

**Tratar**

Abra a solicitação. O painel **Ações** reúne os grupos:

1. **Verificação e decisão**: **Registrar verificação** (com a referência do atendimento em que a identidade foi conferida), **Propor decisão**, **Aprovar** e **Recusar**. Na eliminação, a aprovação precisa ser feita por outra pessoa.
2. **Execução**: **Executar** aplica a decisão nas fontes de dados registradas. No tipo acesso, o extrato é gerado em **Processamentos** e fica disponível por 7 dias. A anonimização é irreversível.
3. **Resposta ao solicitante**: **Registrar resposta** e, depois, **Encerrar**.
4. **Retenção legal**: **Aplicar retenção** e **Liberar retenção** marcam a solicitação e impedem o descarte dos dados alcançados até a liberação.

A **Linha do tempo** registra cada passo. As situações são **Recebida**, **Verificada**, **Em análise**, **Deferida**, **Recusada**, **Executada**, **Respondida** e **Encerrada**.

Documentos já emitidos, como faturas, comprovantes e romaneios em PDF, são preservados na eliminação. A resposta ao titular informa isso.

### Retenções legais da empresa

Use quando um processo, uma auditoria ou uma requisição de autoridade exigir que dados sejam mantidos.

1. Em **Administração → Privacidade**, vá até **Retenções legais ativas** e clique em **Aplicar retenção legal**.
2. Escolha o **Cliente (opcional)** e a **Categoria de retenção (opcional)** e informe o **Motivo**, sem dados pessoais.
   - Sem cliente, a retenção vale para a empresa toda.
   - Sem categoria, ela alcança todas as categorias e também impede a eliminação de titulares.
   - Com categoria, impede só o descarte automático daquela categoria.
3. Confirme em **Aplicar retenção**.

Para encerrar, clique em **Liberar** na linha da retenção e informe o motivo. Retenções aplicadas a partir de uma solicitação de titular são liberadas na própria solicitação.

---

## 12. Notificações e processamentos

### Notificações

1. Clique no ícone de notificações no cabeçalho.
2. Marque **Somente não lidas** para reduzir a lista.
3. Use **Abrir** para ir ao recurso relacionado e **Marcar como lida** em cada aviso, ou **Marcar todas como lidas**.
4. Clique em **Preferências** e marque, em **Receber por e-mail**, os eventos que também devem chegar por e-mail. Clique em **Salvar preferências**.

Os avisos no portal são obrigatórios. Se a instalação não envia e-mails, as preferências ficam salvas para quando o envio estiver configurado.

### Processamentos

1. Clique em **Processamentos** no cabeçalho. No portal do cliente, a tela se chama **Meus processamentos**.
2. Filtre por situação: **Na fila**, **Em execução**, **Concluído**, **Parcial**, **Falhou**, **Cancelado** ou **Expirado**.
3. Abra um item para ver **Progresso**, **Resultado** e **Itens**, com o código e a observação de cada falha.
4. Se houver arquivo pronto, clique em **Baixar resultado**.

Importações, relatórios, exportações, emissão de documentos, lotes de impressão e propostas de rota aparecem aqui.

### Arquivos

Anexos e arquivos gerados passam por verificação de segurança antes da liberação. A ficha do arquivo mostra **Situação** (**Em quarentena**, **Liberado**, **Rejeitado**, **Expirado** ou **Removido**), **Finalidade**, **Tipo**, **Tamanho** e **Expira em**. Use **Baixar arquivo** quando estiver liberado.

---

## 13. Se algo não funcionar

| Mensagem ou situação | Como seguir |
| --- | --- |
| **Sua sessão terminou.** Entre novamente para continuar. | Entre de novo e selecione o contexto. |
| **403 · Acesso restrito** ou "Acesso restrito para o seu perfil." | Use **Trocar contexto** ou peça ao administrador para conferir o seu perfil e as suas filiais. |
| "O contexto atual é do portal do cliente. Troque de contexto para acessar o portal administrativo." (ou o inverso) | Abra **Trocar contexto** e escolha um vínculo do portal desejado. |
| Um menu ou botão não aparece | Confira o portal, a filial e o perfil no cabeçalho. Algumas ações só aparecem em determinada situação do registro. |
| **Versão desatualizada.** "Alguém alterou o registro. Recarregue para comparar com a versão atual; seu rascunho foi mantido." | Clique em **Carregar versão atual**, compare e aplique a alteração de novo. |
| "Atualize a versão do registro antes de repetir o comando." | Recarregue o registro e repita a ação. |
| **404 · Não encontrado** ou "Registro não encontrado." | Confira o endereço e o contexto. O registro pode não estar disponível para a sua filial. |
| Um registro não aparece na lista | Limpe os filtros e a pesquisa, confira o contexto e tente de novo. |
| "Sem conexão com o servidor. Verifique a rede e tente novamente." | Confira a conexão e repita. |
| "Muitas tentativas. Aguarde alguns instantes e tente novamente." | Espere um pouco antes de repetir. |
| "Não foi possível concluir agora. Seus dados continuam na tela; tente novamente." | Tente de novo. Se persistir, anote o **Protocolo** exibido. |
| **Não foi possível carregar.** | Clique em **Tentar novamente**. |
| "Arquivo em verificação. O download fica disponível após a liberação." / **Em quarentena** | Aguarde alguns instantes e atualize a tela. |
| "Formato não aceito." ou "Arquivo maior que o permitido." | Envie o arquivo em um dos formatos e tamanhos indicados abaixo do campo. |
| "O arquivo foi recusado na verificação de segurança e não foi processado." | Gere o arquivo de novo a partir de uma fonte confiável e envie outra vez. |
| "O arquivo não segue o modelo. Baixe o modelo atual e copie os dados para ele." | Baixe o modelo na tela de importação e reenvie. |
| O resultado do processamento não está disponível | Abra o item em **Processamentos** e confira se ainda está em execução, falhou ou expirou. Se expirou, gere de novo. |
| **Sem tabela de preço.** no simulador ou no aceite | Publique uma tabela vigente para o serviço, o cliente e a filial em **Financeiro → Tarifas**. |
| "Endereço fora da área de cobertura." | Confira a faixa de CEP em **Cadastros → Áreas** ou registre uma exceção de cobertura, se a empresa permitir. |
| Uma aprovação é recusada para você | Faturas, acertos, perdas e eliminações exigem a decisão de outra pessoa, diferente de quem propôs. |
| Um erro aparece repetidamente | Informe ao suporte o horário, a tela, o contexto, o passo realizado e o **Protocolo**, se exibido. Não compartilhe senhas, códigos de convite, códigos de recuperação nem dados pessoais. |
