# LogiFlow

LogiFlow é um TMS web de código aberto em desenvolvimento para distribuição urbana e operações de última milha no Brasil. O projeto inclui um site institucional e dois portais, um para a operação logística e outro para os clientes da transportadora.

A arquitetura prevista é um monolito modular em .NET 10 e PostgreSQL, com React, TypeScript e Vite em um único frontend. Docker Compose orquestra a aplicação, Nginx, PostgreSQL e MinIO. O idioma inicial é português do Brasil.

## Documentação

- [Manual de uso](docs/manual-de-uso.md)
- [Guia de leitura e catálogo do produto](docs/README.md)
- [Módulos, requisitos e contratos](docs/modulos/README.md)
- [Pacotes e ordem de implementação](docs/planejamento/pacotes.md)
- [Decisões de negócio pendentes](docs/planejamento/decisoes.md)
- [Status de implementação](docs/planejamento/status.md)
- [Instruções para agentes](AGENTS.md)

A branch principal reúne a especificação e a implementação. O site institucional e os portais da fundação (PK-01 e PK-02) já estão integrados; o [status](docs/planejamento/status.md) indica o andamento de cada pacote.

## Licença

[GNU Affero General Public License, versão 3](LICENSE).
