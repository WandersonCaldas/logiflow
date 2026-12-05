# Especificação do LogiFlow

## Comece pelo seu papel

- Produto e operação: [visão e escopo](operacao/visao.md), [glossário](operacao/glossario.md), [fluxos e exceções](operacao/fluxos.md) e [decisões](planejamento/decisoes.md).
- Implementação: [ordem e pacotes](planejamento/pacotes.md), [módulos](modulos/README.md) e os contratos transversais abaixo. Cada módulo reúne RF, RN, telas, endpoints, tabelas, estados e aceites daquele domínio.
- Revisão: [rastreabilidade](rastreabilidade-funcional.md), [RNF](fundacao/requisitos-nao-funcionais.md), [testes](planejamento/testes.md) e [status](planejamento/status.md).

## Contratos transversais

| Assunto | Referência |
| --- | --- |
| Responsabilidades, dependências e transações | [Arquitetura](fundacao/arquitetura.md) |
| HTTP, DTOs e erros | [API](fundacao/api.md), [tipos compartilhados](fundacao/tipos.md), [projeções](fundacao/projecoes.md) |
| Schemas, tipos, relacionamentos e integridade | [Modelo de dados](fundacao/dados.md) |
| Perfis, escopos e autorização | [Matriz de permissões](fundacao/permissoes.md) |
| Segurança, sessão, privacidade e auditoria | [Segurança](fundacao/seguranca.md) |
| Padrão visual e componentes | [Design system](fundacao/design.md) |
| Infraestrutura e continuidade | [Docker e implantação](fundacao/docker.md), [backup e recuperação](fundacao/recuperacao.md) |
| Indicadores e relatórios | [Catálogo analítico](operacao/relatorios.md) |
| Base externa e escolhas derivadas | [Referências](planejamento/referencias.md) |

## Como resolver inconsistências

Use o módulo como fonte canônica para comportamento local e as fundações para regras comuns. Uma exceção de módulo precisa referenciar a regra transversal e delimitar o efeito. Registre decisões de negócio pendentes em um único arquivo. As premissas operacionais propostas são baselines implementáveis em ambiente fictício até aprovação dos valores de produção.
