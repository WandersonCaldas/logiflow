# Manual de uso do LogiFlow

Este manual descreve a prévia atual do LogiFlow. Ela inclui o site institucional, uma demonstração com dados fictícios, o acesso aos portais e as telas de administração, equipe, notificações e processamentos. Use os links da seção [Operação logística](#operação-logística) para consultar os fluxos previstos para as próximas entregas.

## Acesso pelo navegador

Abra o endereço da instalação fornecido pelo responsável pelo ambiente. Na prévia desta VPS, o LogiFlow atende na porta **7100** e está disponível por encaminhamento de porta. Se o VS Code estiver conectado à VPS, abra a aba **Portas** e use **Abrir no navegador** na porta **7100**. No seu computador, use `http://localhost:7100` depois que a porta estiver encaminhada para esse endereço. Se estiver sem encaminhamento, peça ao responsável pelo ambiente o link da prévia.

| Caminho no endereço da instalação | O que abre |
| --- | --- |
| `/` | Site institucional, com acesso à demonstração e aos portais |
| `/demonstracao` | Exemplos de painel, expedição, rastreamento do cliente e devolução |
| `/documentacao` | Guia público e links do projeto |
| `/perguntas` | Perguntas frequentes |
| `/entrar` | Tela de login |
| `/admin` | Portal administrativo, para quem tem vínculo interno |
| `/cliente` | Portal do cliente, para quem tem vínculo com um cliente |
| `/convite` | Aceite de convite |
| `/recuperar-acesso` | Recuperação de senha |

Para conhecer a interface sem conta, abra **Demonstração** e alterne entre os exemplos. Os registros são fictícios. As ações da demonstração servem para conhecer a interface.

## Entrar e trocar de contexto

1. Clique em **Entrar** e informe o e-mail e a senha da sua conta.
2. Se a tela pedir a verificação em duas etapas, informe o código do aplicativo autenticador ou um código de recuperação disponível. Se o sistema solicitar a configuração inicial, siga a orientação exibida e guarde os códigos de recuperação em local seguro.
3. Em **Selecionar contexto**, escolha a empresa e o portal. No portal administrativo, escolha uma filial quando o seletor aparecer. Clique em **Entrar** no contexto escolhido.
4. Confira o contexto no cabeçalho antes de alterar cadastros ou usuários. Para trabalhar em outra empresa, cliente ou filial, abra o menu do seu usuário e selecione **Trocar contexto**.

O **Painel** mostra indicadores e atalhos de acordo com o vínculo ativo. Na prévia, as filas e os indicadores disponíveis são de administração, como convites, notificações e processamentos. Os menus e as ações variam conforme o perfil e a filial.

### Aceitar um convite

1. Abra o link recebido ou acesse `/convite` e cole o código repassado pelo administrador.
2. Se for seu primeiro acesso, informe seu nome e crie uma senha de 12 a 128 caracteres. Se já tiver conta com o e-mail do convite, entre com essa conta e aceite o novo vínculo.
3. Depois da confirmação, entre no sistema e selecione o contexto do convite. Se o código expirou, peça um novo ao administrador que fez o convite.

### Recuperar a senha ou cuidar da conta

- Em **Entrar**, abra **Recuperar acesso**. Informe o e-mail para solicitar a recuperação ou use o formulário de código se já o tiver. Quando o e-mail não estiver configurado, o administrador autorizado pode fornecer um código por um canal verificado.
- Em **Minha conta**, altere a senha, gerencie a verificação em duas etapas e consulte as sessões. Encerre as sessões que não reconhecer.
- Use **Sair** no menu do usuário ao terminar em um computador compartilhado.

## Portal administrativo

### Consultar a empresa, cadastrar filiais e depósitos

- **Administração → Empresa** mostra os dados da empresa do contexto ativo.
- Em **Administração → Filiais**, clique em **Nova filial**. Preencha código, nome, fuso horário, calendário e endereço. O código é único na empresa. Para alterar uma filial, abra o registro na lista. Para inativar ou reativar, use a ação do registro e confirme.
- Em **Administração → Depósitos**, clique em **Novo depósito**. Selecione a filial e preencha código, nome, área de triagem e endereço. O código é único na filial. A lista permite filtrar por filial e estado.

Se faltar um calendário para cadastrar a filial, confirme com a administração da instalação quais calendários estão disponíveis. A gestão de calendários faz parte de uma entrega posterior.

### Gerenciar usuários e permissões

1. Em **Administração → Usuários e Perfis → Usuários**, escolha **Convidar usuário**.
2. Informe o e-mail, o perfil e o alcance de filiais. Confirme o convite. Se escolher entrega manual, copie o código enquanto estiver na tela e repasse-o à pessoa certa por um canal verificado.
3. Use a aba **Convites** para acompanhar o aceite ou revogar um convite pendente. Na lista **Usuários**, abra o vínculo para alterar perfil, filiais ou situação. A recuperação manual de acesso também fica nos detalhes do vínculo, para quem tem autorização.
4. Na aba **Perfis**, consulte as permissões. Para criar um perfil interno, clique em **Novo perfil**, selecione as permissões necessárias e grave. Use perfis com o alcance necessário para a função. Os perfis-base são protegidos.

O acesso inicial de um cliente depende de um cliente com portal habilitado. Na prévia, o cadastro integrado de clientes fica para uma próxima entrega. Para experimentar o portal do cliente, use um vínculo de demonstração fornecido pelo responsável pelo ambiente.

## Portal do cliente

1. Entre e escolha o **Portal do cliente** no contexto da empresa correspondente.
2. Em **Conta da empresa → Equipe**, consulte os membros, se seu perfil permitir.
3. Para convidar alguém, clique em **Convidar pessoa**, informe e-mail e perfil e escolha como entregar o convite. Use a aba **Convites** para consultar ou revogar convites pendentes. Quem tem permissão para gerenciar a equipe também pode alterar o perfil e a situação de um membro ou emitir um código de recuperação.

## Notificações e processamentos

- Abra **Notificações** no cabeçalho para consultar os avisos. Use **Somente não lidas** para reduzir a lista. Marque uma mensagem ou escolha **Marcar todas como lidas**. Quando houver um recurso disponível, use **Abrir**.
- Em **Preferências de notificação**, selecione quais avisos também devem chegar por e-mail e salve. Os avisos continuam no portal. Se a tela informar que o e-mail não está configurado, as preferências ficam guardadas e os avisos chegam pelo portal.
- Abra **Processamentos** no cabeçalho para acompanhar tarefas em segundo plano. Abra um item para ver o progresso e as falhas registradas. Se houver um arquivo pronto e autorizado, use **Baixar resultado**. A lista pode estar vazia no primeiro acesso.

## Operação logística

A **Demonstração** ilustra o painel, a expedição, o rastreamento e a devolução. Confira abaixo os guias de cada jornada planejada. A operação real pelo portal será disponibilizada conforme a implementação dos módulos.

| Jornada | Onde consultar |
| --- | --- |
| Solicitar, agendar e executar coletas | [Coletas](modulos/09-coletas.md) |
| Importar planilhas, aceitar encomendas e imprimir documentos | [Importação](modulos/08-importacoes.md) · [Encomendas](modulos/10-encomendas.md) · [Minutas e etiquetas](modulos/11-minutas-etiquetas.md) |
| Receber e conferir volumes, planejar rotas e despachar | [Custódia](modulos/12-custodia.md) · [Expedição](modulos/13-expedicao.md) · [Roteirização](modulos/14-roteirizacao.md) · [Romaneios](modulos/15-romaneios.md) |
| Registrar entregas, tratar exceções e acompanhar retornos | [Entregas](modulos/16-entregas.md) · [Ocorrências](modulos/17-ocorrencias.md) · [Comprovantes](modulos/18-comprovantes.md) · [Reentregas e devoluções](modulos/19-reversa.md) |
| Acompanhar prazos e fechar serviços e repasses | [SLA e relatórios](modulos/20-indicadores.md) · [Faturamento](modulos/21-faturamento.md) · [Comissões](modulos/22-comissoes.md) |

Para conhecer a sequência completa, consulte os [fluxos operacionais integrados](operacao/fluxos.md).

## Se algo não funcionar

| Situação | Como seguir |
| --- | --- |
| O navegador não se conecta | Confira o endereço da instalação ou se a porta 7100 da VPS está encaminhada. |
| A sessão terminou | Volte a **Entrar** e selecione o contexto novamente. |
| Um menu ou botão não aparece | Confira o portal, a filial e o perfil. Se precisar da ação, peça ao administrador para conferir seu vínculo. |
| Um registro não aparece na lista | Limpe os filtros, confira o contexto e faça uma nova busca. |
| A tela informa uma versão desatualizada | Recarregue o registro, confira as alterações e aplique a edição novamente. |
| O resultado do processamento não está disponível | Abra os detalhes e confira se a tarefa ainda está em execução, falhou ou expirou. Entre em contato com o administrador se precisar de ajuda. |
| Um erro aparece repetidamente | Informe ao suporte o horário, a tela, o contexto, o passo realizado e o protocolo de erro, se exibido. Preserve senhas, códigos de convite, códigos de recuperação e dados pessoais. |
