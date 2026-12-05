import { Link } from 'react-router';
import { Icon } from '../../components/Icon';
import { site, sourceFile, sourceRefLabel } from '../config';
import { usePageMeta } from '../seo';

const tasks: { id: string; group: string; items: { title: string; text: string; href: string }[] }[] = [
  {
    id: 'implantar',
    group: 'Implantar',
    items: [
      { title: 'Instalar em uma VPS', text: 'Requisitos, serviços do Compose e primeira subida.', href: '#instalacao' },
      { title: 'Configurar domínio e TLS', text: 'Nginx único publicado, HTTPS e cabeçalhos de segurança.', href: sourceFile('docs/fundacao/docker.md') },
      { title: 'Backup e recuperação', text: 'Rotina, restauração testada e retenção.', href: sourceFile('docs/fundacao/recuperacao.md') },
      { title: 'Atualizar de versão', text: 'Imagens imutáveis, migração única e rollback.', href: sourceFile('docs/fundacao/docker.md') },
    ],
  },
  {
    id: 'configurar',
    group: 'Configurar a operação',
    items: [
      { title: 'Empresa, filiais e depósitos', text: 'Estrutura da operação e escopo de cada usuário.', href: sourceFile('docs/modulos/03-organizacao.md') },
      { title: 'Usuários, perfis e convites', text: 'Acesso por perfil nos dois portais e MFA.', href: sourceFile('docs/modulos/02-acesso.md') },
      { title: 'Clientes e destinatários', text: 'Contratantes, agenda isolada e acesso ao portal do cliente.', href: sourceFile('docs/modulos/04-clientes.md') },
      { title: 'Serviços e tabelas de preço', text: 'Cobertura, elegibilidade e simulação de frete.', href: sourceFile('docs/modulos/07-tarifas.md') },
    ],
  },
  {
    id: 'operar',
    group: 'Operar o dia',
    items: [
      { title: 'Importar encomendas', text: 'CSV/XLSX com pré-validação e resultado por linha.', href: sourceFile('docs/modulos/08-importacoes.md') },
      { title: 'Imprimir etiquetas', text: 'Etiqueta 100×150, minuta e leitura de volumes.', href: sourceFile('docs/modulos/11-minutas-etiquetas.md') },
      { title: 'Expedir e fechar rotas', text: 'Conferência de saída, romaneio e retorno.', href: sourceFile('docs/modulos/15-romaneios.md') },
      { title: 'Faturar e acertar', text: 'Fatura operacional, baixas e comissões.', href: sourceFile('docs/modulos/21-faturamento.md') },
    ],
  },
];

const requirements = [
  'VPS Linux com Docker Engine e Docker Compose v2 (com suporte a --wait)',
  'Git para obter o código-fonte da versão desejada',
  'Um domínio apontado para a VPS, para HTTPS',
  'Armazenamento para banco, arquivos e backups fora do host',
];

const commands: { text: string; cmd: string }[] = [
  { text: 'Obtenha o código-fonte da versão desejada.', cmd: `git clone ${site.sourceUrl}.git logiflow\ncd logiflow` },
  { text: 'Defina domínio e versão. Segredos ficam em arquivos fora do Git, conforme o guia de implantação.', cmd: 'export LOGIFLOW_DOMAIN=logiflow.exemplo.test\nexport LOGIFLOW_VERSION=' + site.version },
  { text: 'Suba os serviços e aguarde a prontidão de banco, armazenamento, API, frontend e proxy.', cmd: 'docker compose -f compose.yaml -f compose.prod.yaml up -d --wait' },
];

/** Documentação pública (TL-01-03): índice por tarefa, instalação e atalhos. Conteúdo textual prerenderizado. */
export function DocsPage() {
  usePageMeta('docs');
  return (
    <div className="lf-s-page">
      <header className="lf-s-page-head lf-s-container">
        <p className="lf-s-kicker">Documentação</p>
        <h1 className="lf-s-display lf-s-display--page">Instale, configure e opere</h1>
        <p className="lf-s-lead">
          Guias por tarefa, instalação com Docker Compose e a especificação completa do produto, sempre na mesma versão do
          código publicado.
        </p>
      </header>

      <div className="lf-s-container lf-s-doc-layout">
        <aside className="lf-s-doc-aside" aria-labelledby="atalhos-title">
          <h2 id="atalhos-title" className="lf-s-aside-title">
            Atalhos
          </h2>
          <ul className="lf-s-shortcuts">
            <li>
              <a href={site.sourceUrl}>
                <Icon name="external" />
                Repositório no GitHub
              </a>
            </li>
            <li>
              <a href={site.sourceTreeUrl}>
                <Icon name="file" />
                Código desta versão ({sourceRefLabel()})
              </a>
            </li>
            <li>
              <Link to="/licenca">
                <Icon name="shield" />
                Licença AGPL-3.0
              </Link>
            </li>
            <li>
              <a href="/referencia-api">
                <Icon name="jobs" />
                Referência da API (OpenAPI)
              </a>
              <span className="lf-s-aside-note">Disponível quando habilitada no ambiente.</span>
            </li>
            <li>
              <Link to="/perguntas">
                <Icon name="info" />
                Perguntas frequentes
              </Link>
            </li>
          </ul>
        </aside>

        <div className="lf-s-doc-main">
          <section aria-labelledby="tarefas-title" className="lf-s-doc-section">
            <h2 id="tarefas-title" className="lf-s-subtitle">
              Por tarefa
            </h2>
            <div className="lf-s-task-groups">
              {tasks.map((g) => (
                <section key={g.id} aria-labelledby={`grupo-${g.id}`} className="lf-s-task-group">
                  <h3 id={`grupo-${g.id}`}>{g.group}</h3>
                  <ul>
                    {g.items.map((t) => (
                      <li key={t.title}>
                        <a href={t.href}>
                          <strong>{t.title}</strong>
                          <span>{t.text}</span>
                        </a>
                      </li>
                    ))}
                  </ul>
                </section>
              ))}
            </div>
          </section>

          <section id="instalacao" aria-labelledby="instalacao-title" className="lf-s-doc-section">
            <h2 id="instalacao-title" className="lf-s-subtitle">
              Instalação
            </h2>
            <p>
              O LogiFlow roda inteiro em containers: Nginx, frontend estático, API .NET, PostgreSQL, armazenamento de
              arquivos e verificação de anexos. Em produção, só o Nginx fica exposto.
            </p>
            <h3 className="lf-s-doc-h3">Requisitos</h3>
            <ul className="lf-s-checks">
              {requirements.map((r) => (
                <li key={r}>{r}</li>
              ))}
            </ul>
            <h3 className="lf-s-doc-h3">Passos</h3>
            <ol className="lf-s-install">
              {commands.map((c) => (
                <li key={c.cmd}>
                  <p>{c.text}</p>
                  <pre className="lf-s-code">
                    <code>{c.cmd}</code>
                  </pre>
                </li>
              ))}
            </ol>
            <p>
              O guia completo, com segredos, TLS, migrações, backup e procedimento de atualização, está em{' '}
              <a href={sourceFile('docs/fundacao/docker.md')}>Docker, implantação e manutenção</a>.
            </p>
          </section>

          <section aria-labelledby="spec-title" className="lf-s-doc-section">
            <h2 id="spec-title" className="lf-s-subtitle">
              Especificação do produto
            </h2>
            <p>
              Requisitos, regras de negócio, telas e contratos de API de cada módulo estão versionados com o código. Use-os
              como referência de comportamento.
            </p>
            <ul className="lf-s-link-list">
              <li>
                <a href={sourceFile('docs/README.md')}>Guia de leitura da especificação</a>
              </li>
              <li>
                <a href={sourceFile('docs/modulos/README.md')}>Catálogo de módulos</a>
              </li>
              <li>
                <a href={sourceFile('docs/fundacao/api.md')}>Contrato HTTP, DTOs e erros</a>
              </li>
              <li>
                <a href={sourceFile('docs/fundacao/seguranca.md')}>Segurança, sessão e privacidade</a>
              </li>
            </ul>
          </section>
        </div>
      </div>
    </div>
  );
}
