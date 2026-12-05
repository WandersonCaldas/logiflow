# LogiFlow

LogiFlow é a especificação de um TMS web de código aberto para distribuição urbana e operações de última milha no Brasil. O portal administrativo cobre a operação da solicitação ao acerto financeiro. O portal do cliente permite solicitar serviços, acompanhar exceções e consultar comprovantes e faturamento. A aplicação também inclui um site institucional.

A arquitetura prevista é um monolito modular em .NET 10 e PostgreSQL, com React, TypeScript e Vite em um único frontend. Docker Compose orquestra a aplicação, Nginx, PostgreSQL e MinIO. O idioma inicial é português do Brasil.

## Documentação

- [Guia de leitura e catálogo do produto](docs/README.md)
- [Módulos, requisitos e contratos](docs/modulos/README.md)
- [Pacotes e ordem de implementação](docs/planejamento/pacotes.md)
- [Decisões de negócio pendentes](docs/planejamento/decisoes.md)
- [Status de implementação](docs/planejamento/status.md)
- [Instruções para agentes](AGENTS.md)

O repositório está na fase de especificação. Os comandos descritos para a aplicação são entregáveis da implementação.

## Licença

[GNU Affero General Public License, versão 3](LICENSE).
