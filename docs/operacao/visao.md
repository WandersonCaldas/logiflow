# Visão e escopo

O LogiFlow coordena a execução diária de transportadoras urbanas, operadores regionais, varejistas e embarcadores com distribuição local. Uma instalação pode atender várias empresas, cada uma com filiais, depósitos e clientes. A unidade física de rastreio é o volume e a unidade comercial é a encomenda. O projeto é web, open source sob AGPL-3.0, implantável em VPS Linux e inicialmente traduzido para português do Brasil.

## Objetivos verificáveis

- Operar um dia completo pelo portal administrativo, incluindo digitação em contingência de leitura, planejamento sem servidor externo, impressão local, entrega manual, conciliação e baixa financeira.
- Permitir que um cliente encontre suas cargas, pendências e documentos sem intervenção administrativa, respeitando o papel de cada usuário.
- Rastrear toda mudança de posse e todo efeito financeiro até evento, documento, ator e responsável.
- Isolar empresas, filiais e clientes no acesso a dados, arquivos, ações em lote, filas e consultas agregadas.

## Abrangência

| Área | Módulos |
| --- | --- |
| Institucional e acessos | M01, M02 |
| Estrutura e cadastros | M03–M07, M25 |
| Entrada operacional e identificação | M08–M11 |
| Movimentação, expedição e planejamento | M12–M15 |
| Última milha e exceções | M16–M19 |
| SLA, visibilidade e relatórios | M20, M23 |
| Financeiro operacional | M07, M21, M22 |
| Governança | M24, M25 |

A especificação inclui triagem, conciliação física, transferências, disponibilidade de frota, verificação de cobertura, agenda de destinatários, recuperação de acesso, gestão de anexos, privacidade e estados de processamento. Esses recursos fecham lacunas do fluxo principal e têm módulos e critérios de aceite.

O escopo exclui portal do entregador, PWA, aplicativos móveis nativos, IA, GPS contínuo, CT-e, MDF-e, WMS, longa distância, marketplaces e comércio do SaaS, incluindo planos, checkout e cobrança recorrente. A coleta e a entrega podem ser registradas administrativamente em nome do responsável físico a partir de evidência operacional. Faturamento é a cobrança pelos serviços logísticos e comissões correspondem à remuneração operacional dos entregadores.

Exemplos, sementes, importações e demonstrações usam identidades e dados criados para o teste. A landing page usa a mesma base técnica e a mesma identidade visual dos portais, com composição institucional própria.
