# Matriz de permissões

Os perfis-base a seguir descrevem o padrão inicial. Cada endpoint tem capacidade de ação e lista de papéis na matriz correspondente. Para uma mutação, o servidor exige capacidade efetiva, portal, tenant, estado da conta, alcance do recurso e regras do comando.

- [Administrativo](acesso-admin.md)
- [Cliente](acesso-cliente.md)
- [Conta](acesso-conta.md)
- [Público](acesso-publica.md)

| Papel | Alcance padrão |
| --- | --- |
| TA | Administrador da empresa. Gerencia configurações, delegações e operação, exceto privacidade especializada. |
| OS | Supervisor da operação. Trata exceções, posse, reversões e operação nas filiais permitidas. |
| OP | Operador logístico. Registra coletas, entrada, triagem, expedição, tentativas e evidências nas filiais permitidas. |
| PL | Planejador. Monta planos, reserva frota e lê filas relacionadas. |
| FI | Financeiro interno. Tarifas, faturamento, recebimentos, ajustes e comissões nas filiais permitidas. |
| AU | Auditor. Leitura e exportações explicitamente concedidas, com mascaramento. |
| PP | Responsável por privacidade. Tratamento das solicitações e casos de privacidade e anexos autorizados. |
| CA | Administrador do cliente. Gerencia equipe do próprio cliente e tem acesso a operações e financeiro. |
| CO | Operador do cliente. Cria solicitações, importa, acompanha e propõe correções. |
| CF | Financeiro do cliente. Lê financeiro, faturas e projeções relacionadas. |
| CL | Leitor do cliente. Acompanha operações, ocorrências, comprovantes e relatórios não financeiros. |
| SE | Sessão autenticada ou etapa restrita de autenticação indicada no M02. |
| PU | Endpoint de autenticação sem sessão ativa, protegido por limite, intenção e validações do M02. |

As capacidades são chaves `modulo.operacao`. Perfis internos personalizados podem combinar capacidades administrativas delegáveis. Grants de privacidade, aprovação financeira e acesso global são sensíveis e exigem capacidade equivalente do delegante. Perfis do cliente se limitam a CA, CO, CF e CL, sem alteração de capacidades internas. Administrador de cliente escolhe dentre esses modelos. Auditoria, exportação, download e cálculo financeiro não herdam permissão de leitura comum. Decisões que exigem dois atores comparam identidade da conta, inclusive entre papéis ou vínculos diferentes.

Filial é filtro validado, nunca fonte de autorização. Para atribuir cliente/filial a operação nova, a combinação tem de ser ativa. Vínculo histórico mantém as chaves originais mesmo se a associação operacional for retirada. Todo papel interno requer filiais explícitas ou grant global explicitamente concedido. Usuários de cliente sempre recebem tenant e clientId do vínculo, sem filtro alternativo; recursos com projeção financeira exigem capacidade adicional além da projeção operacional. A capacidade da ação é aplicada a todos os itens, inclusive contagens, arquivos, sugestões, agendamentos e registros criados por jobs.

## Visibilidade de navegação

Menu e ações usam permissões efetivas de `SessionView`. A tela usa os endpoints do portal correspondente e esconde ações sem capacidades para o estado corrente. Associações de telas e ações no catálogo de módulos servem para rastreabilidade. A autorização no servidor é decisiva. Navegação direta sem capacidade global exibe página 403; identificador inexistente ou fora do escopo exibe 404. Para atalhos entre módulos, o destino reaplica as próprias regras.

## Escopos especiais

- Transferências: origem cria, cancela antes da saída e embarca. Destino recebe. Leitura permitida a uma ponta usa projeção do cabeçalho e carga necessária para cumprir sua parte. Nenhuma outra unidade é autorizada.
- Custódia: posição corrente tem filial corrente. O movimento guarda filial de origem e destino, com leitura histórica restrita à participação da unidade. Recebimento de transferência ativa a filial destino para aquele volume via M10. A filial comercial conserva seu histórico e dados financeiros. Uma filial destino usa projeções limitadas ao volume e não vê o preço nem volumes sob guarda alheia. Autorizações de atualização de posse consultam guarda ativa no banco e não apenas a filial comercial.
- Relatórios, arquivos e jobs: além da capacidade do endpoint genérico, exigir grants originais para cada finalidade, entidade e campos. Relatório financeiro interno requer `faturamento.read`, relatório de comissões requer `comissoes.read`, e faturamento do cliente requer `faturamento.read-client`.
- Conta global: listar vínculos e escolher contexto por rotinas restritas à própria conta. Segredos e claims de outra conta não são retornados.
