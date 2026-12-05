# Docker, implantação e manutenção

## Contrato de desenvolvimento

A VPS Linux precisa de Docker Engine e Compose v2 com suporte a `--wait`, Git, armazenamento e conectividade a registries. Todo SDK, runtime, compilador, navegador headless, gerador de OpenAPI, migração, teste e ferramenta de dados executa em container. Agentes cuidam da configuração e operação. Serviços previstos em `compose.yaml`, sobreposições `compose.dev.yaml` e `compose.prod.yaml`. Sementes fictícias só no desenvolvimento/teste.

| Serviço | Desenvolvimento | Produção |
| --- | --- | --- |
| nginx | Porta HTTP só em loopback (ex. 8080), proxy Vite e API | Expõe 80/443, redireciona para TLS, serve/proxy frontend e API |
| frontend | Node LTS em container, Vite com HMR | Build multi-stage estático servido em container frontend HTTP interno, sem Node de runtime |
| backend | SDK .NET 10 com hot reload e runtime | Runtime ASP.NET Core 10 non-root, worker no mesmo processo |
| postgres | Volume dedicado, major 18 | Volume dedicado, rede privada e credenciais segregadas |
| minio | Build fixado e volume privado | Binário/distribuição validada, volume privado e credenciais restritas |
| scan | Scanner de anexos em container interno | Serviço interno ou ferramenta local em container, assinatura verificada |
| migrate | Job one-shot dependente de DB saudável | Aplicação única por release com credencial separada |
| init-storage | One-shot para buckets e policies | Provisionamento idempotente com credencial restrita |
| test | Perfis de domínio, integração e E2E headless | Executado em ambiente isolado de aceite |
| maintenance | Profile backup, restauração, seed/test e diagnósticos | Utilitários containerizados com volumes e credenciais mínimos |

Do checkout íntegro, o comando futuro `docker compose -f compose.yaml -f compose.dev.yaml up --build -d --wait` gera segredos locais em volume dev dedicado via init e sobe dependências, migrations, armazenamento, backend, frontend e proxy. Nova execução preserva dados e segredos. Credenciais fictícias são geradas em setup e exibidas somente na saída de comando explícito de desenvolvimento. `docker compose -f compose.yaml -f compose.dev.yaml --profile test run --rm test` executa a suíte, com banco/buckets separados por execução. CI usa os mesmos containers e executa lint, build, OpenAPI, testes e scans em Docker. Tooling de teste de rede, acessibilidade e validação de impressão usa navegador headless dentro do container e gera artefatos revisáveis.

Readiness encadeada: serviços de dados saudáveis, `migrate` e `init-storage` com conclusão bem-sucedida, API pronta, frontend/proxy prontos. Health checks distintos e timeouts explícitos. API reestabelece dependências em falha em execução. Redes: edge para Nginx e serviços web; data interna para backend/PostgreSQL/MinIO/scan; jobs mínimos entram somente na rede necessária. Em produção publicar só Nginx. Nenhum container recebe Docker socket; processos de runtime non-root sempre que suportados, capabilities reduzidas, rootFS somente leitura onde viável, tmpfs e limites de CPU, memória e storage. Banco, MinIO, segredos de desenvolvimento e chaves persistem em volumes distintos; backups em destino fora do host. Limitar tamanho/tempo de requests nos dois níveis, com limites da API mais finos. Headers encaminhados são aceitos apenas de Nginx confiável.

## Imagens, segredos e release

Imagens com versões, digest, SBOM, scan de dependências e políticas de reprodutibilidade. Container PostgreSQL com papéis `migrator`, `runtime`, `backup` e operações separadas. Credenciais separadas e montadas em arquivos ou provedor de segredos, sem colocar valores em build args. `.env.example` futura contém nomes e placeholders, por exemplo `LOGIFLOW_DOMAIN`, `LOGIFLOW_DB_PASSWORD_FILE`, `LOGIFLOW_S3_SECRET_FILE`, `LOGIFLOW_JWT_SIGNING_KEY_FILE`, `LOGIFLOW_BACKUP_KEY_FILE`; sem segredos reais. TLS provisionado por tooling em container com renovação validada, e-mail opcional. Por padrão, registrar origem do domínio, aviso de privacidade e URL do código correspondente. Preservar avisos e disponibilizar acesso ao código-fonte correspondente conforme AGPL-3.0.

O repositório comunitário do MinIO foi arquivado e declara distribuição da edição comunitária pelo código-fonte. Em desenvolvimento, fixar revisão verificável e construir em Docker, com proveniência, SBOM e scan. A escolha de distribuição e de responsável pela manutenção e atualizações em produção passa pela decisão D06 e pela auditoria pré-produção. Não aceitar imagem sem origem verificável ou binário antigo sem manutenção. Validar interface S3 de upload, streaming, quarentena, políticas e recuperação no build aprovado. [MinIO](https://github.com/minio/minio).

Procedimento previsto de release: construir e verificar artefatos imutáveis, validar Compose e migrações em homologação, confirmar backup restaurável, obter autorização de produção, aplicar migration one-shot e subir os serviços com `docker compose -f compose.yaml -f compose.prod.yaml up -d --wait`. Validar login, health, proteção de portas, importação fictícia e leitura de arquivos. Para rollback, usar versão anterior se schema compatível. Migrations seguem expansão → migração de dados → contração em releases separados quando houver risco. Na ausência de compatibilidade, usar plano de recuperação aprovado e preservar logs e objetos para reconciliação.

A produção inicial em uma VPS não oferece alta disponibilidade síncrona. Dimensionar CPU, RAM, armazenamento, IOPS e retenção com o [perfil de referência](requisitos-nao-funcionais.md). Monitorar saúde de containers, fila, espaço, crescimento dos volumes, latência e validade do certificado. Nenhuma operação destrutiva ou alteração em produção ocorre sem autorização.
