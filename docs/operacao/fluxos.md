# Fluxos integrados e exceções

Todos os passos abaixo têm alternativa manual no administrativo. Um scanner substitui a digitação do código, com os mesmos efeitos e validações. Atalhos em lote chamam o mesmo comando por item. Os módulos vinculados detalham guardas e projeções.

## FL-01 · Atendimento e coleta

1. Ativar empresa, configurar filial, depósito, cliente, cobertura, serviço, calendário, tarifa e recurso disponível.
2. Cliente ou operador fornece origem, serviço, janela, contato e previsão. M09 valida sintaxe e cria solicitação. Arquivo M08 passa pela prévia e só cria registros após confirmação.
3. Operador valida cobertura e janela, agenda e atribui entregador ou publica rota de coletas. Falta de recurso mantém solicitação agendada, sem posse. Insucesso registra tentativa de coleta e permite reagendar. Cancelamento pré-posse libera as reservas.
4. Vincular encomendas aceitas e volumes, identificar cada unidade e registrar recolhimento. Ausente/danificado fica com ocorrência. A chegada em depósito tem recebimento e triagem M12. É permitido criar encomenda diretamente a partir de uma entrega entregue ao depósito pelo cliente, registrando origem da posse no movimento, sem inventar uma coleta.

## FL-02 · Encomenda e planejamento

1. Cliente ou operador cadastra referência, origem, destino, medidas, serviço e janela. Consulta de cobertura precede aceite, sem efeito sobre edição de rascunho. Em erro de dados, retomar formulário ou corrigir planilha.
2. Operador aceita com validação de versão, cobertura, preço e prazo. Aceite gera código, snapshots e relógio. Com exceção autorizada, informar razão, prazo e valor explícitos. Se tarifa faltar, aceitar apenas sob autorização e faixa de governança da empresa.
3. Emitir minuta e etiquetas. Leitura isolada abre ficha. Em correção de endereço, versionar documentos afetados e preservar códigos dos volumes.
4. Na fila de depósito, selecionar volumes disponíveis, preparar rota manualmente ou solicitar proposta local. Tratar motivos de não alocação e aprovar rascunho, validar e publicar. Coletas podem ser planejadas separadamente. Em colisão de disponibilidade, manter rascunho e realocar.
5. Gerar e fechar romaneio. Conferir saída e diferenças. Com contagem correta, liberar expedição. Posse passa ao entregador e rota entra em execução. Transferência usa romaneio de carga da transferência, separado da rota de última milha, quando o volume precisa chegar a outra base; a origem embarca, o destino recebe e nova rota parte do destino.

## FL-03 · Entrega normal ou parcial

1. Operador registra relatório de campo manualmente, evento ocorridoEm e portador. Seleciona os volumes de uma parada e prepara comprovante conforme serviço.
2. Arquivo exige checagem de quarentena. Onde prova manual é suficiente, registrar recebedor e método. Validação preliminar da prova não confirma entrega.
3. Concluir entrega cria tentativa, vincula comprovante, muda posse dos volumes e publica cronologia quando autorizado. Entrega parcial mantém volumes não entregues sob titular atual. Fatura segue condição de cobrança. Prova só visível após publicação específica.
4. Em falha, registrar motivo e volumes. A ocorrência inclui responsável e, quando pertinente, ação requerida do cliente. Ao final, devolver volumes remanescentes e conferir ausências antes do fechamento do romaneio.
5. Supervisão compensa erro somente com cadeia reversível, evidência, justificativa e ajuste de dependências financeiras. Recalcular projeções e notificar se o erro já estava publicado.

## FL-04 · Correção, reentrega e devolução

1. Cliente sugere correção do endereço ou solicita reentrega após falha. Administrativo avalia elegibilidade, política, prazo e guarda física.
2. Correção aprovada cria nova versão do destino, mantém origem do SLA, registra efeitos e revisa documentação e rota futura. Recusa registra razão autorizada e preserva histórico.
3. Reentrega aprovada pede nova janela, volumes elegíveis e decisão de cobrança. Volta para planejamento, expede, entrega e encerra tratativa associada ao pedido inicial.
4. Devolução aprovada fecha a etapa de entrega dos volumes selecionados e abre transporte de retorno. Conferir cada transferência de posse, obter prova no destino de retorno e confirmar baixa. Entrega e devolução podem coexistir em uma encomenda.
5. Perda é ocorrência com guarda bloqueada e processo de evidência e dupla decisão. A baixa por perda encerra somente os volumes decididos. Um resultado parcial nunca simula entrega ou recebimento físico.

## FL-05 · Faturamento, baixa e comissões

1. Capturar preço na aceitação e origem de encargos ao evento contratual. Verificar pendências e exceções antes de conciliar.
2. Financeiro seleciona filial, cliente e período, monta rascunho, revisa encargos e emite fatura com número e PDF. Jobs publicam artefato e comunicação autorizados.
3. Cliente consulta extrato, fatura e saldo. Financeiro registra recebimento parcial/total. Para crédito ou estorno, propõe ajuste e outra pessoa decide. Emitida nunca tem itens silenciosamente substituídos.
4. Política versionada de comissão gera pendentes/elegíveis por evento. Revisar pendências, fechar por filial/período/entregador, obter aprovação distinta e registrar pagamento. Nova reversão é lançamento compensatório.

## FL-06 · Falhas, privacidade e operação

- Concorrência: se dois operadores agirem sobre o mesmo volume, o segundo recebe erro de versão/estado, carrega estado visível e só depois decide novo comando. Retentativa com a mesma chave não duplica resultado.
- Queda do worker: jobs voltam após lease e a chave de origem evita efeitos repetidos. Arquivos incompletos permanecem indisponíveis até validação. Download revalida vínculo.
- Retirada de acesso: sessão e consultas do portal falham no próximo acesso, jobs pendentes do usuário não persistem novo efeito. Downloads expirados ficam 410 ao dono e 404 fora do escopo.
- Direitos de titular: controlador recebe solicitação por seu canal; responsável valida, decide com impedimentos e executa no M24. Restauração consulta a trilha para reaplicar expurgos/holds antes do retorno ao ambiente.
