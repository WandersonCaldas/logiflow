import { Link } from 'react-router';
import { buttonClass } from '../components/Button';
import { Icon } from '../components/Icon';
import { HeroBackdrop, SegmentArt, SourceArt, StepIcon, type SegmentArtName, type StepIconName } from '../site/art';
import { site } from '../site/config';
import { usePageMeta } from '../site/seo';
import { DeliveriesChart, ExpeditionShot, MetricStrip, ShotChrome, Timeline } from '../site/ui';
import { dashboardMetrics, tracking } from '../site/demo-data';

const facts = [
  { value: '2 portais', text: 'Administrativo e do cliente, com perfis e escopo por empresa, filial e cliente.' },
  { value: '1 volume', text: 'é a unidade de rastreio: cada leitura gera um evento de custódia.' },
  { value: 'AGPL-3.0', text: 'Código aberto, com o fonte correspondente a cada versão publicada.' },
  { value: '1 VPS', text: 'Implantação com Docker Compose, sem serviço externo obrigatório.' },
];

const steps: { id: StepIconName; title: string; text: string; items: string[]; demo: string; demoLabel: string }[] = [
  {
    id: 'solicitar',
    title: 'Solicitar',
    text: 'O cliente pede coletas e cadastra encomendas no portal ou por planilha.',
    items: ['Coletas agendadas', 'Importação CSV/XLSX', 'Cobertura verificada'],
    demo: 'rastreamento',
    demoLabel: 'o portal do cliente',
  },
  {
    id: 'organizar',
    title: 'Organizar',
    text: 'Volumes entram no depósito, recebem etiqueta e passam pela triagem.',
    items: ['Etiqueta 100×150', 'Leitura de entrada', 'Custódia por volume'],
    demo: 'expedicao',
    demoLabel: 'a expedição',
  },
  {
    id: 'expedir',
    title: 'Expedir',
    text: 'Rotas viram romaneios e cada volume é conferido antes de sair.',
    items: ['Roteirização local', 'Romaneio impresso', 'Conferência de saída'],
    demo: 'expedicao',
    demoLabel: 'a conferência',
  },
  {
    id: 'entregar',
    title: 'Entregar',
    text: 'Tentativas, ocorrências e comprovantes ficam na mesma trilha.',
    items: ['Baixa manual', 'Ocorrências com dono', 'Reentrega e devolução'],
    demo: 'devolucao',
    demoLabel: 'uma devolução',
  },
  {
    id: 'conciliar',
    title: 'Conciliar',
    text: 'O retorno da rota fecha a custódia, o faturamento e as comissões.',
    items: ['Fechamento de rota', 'Fatura operacional', 'Acerto de entregadores'],
    demo: 'painel',
    demoLabel: 'o painel',
  },
];

const benefits: { title: string; text: string; module: string }[] = [
  {
    title: 'Sabe onde cada volume está',
    text: 'Entrada, triagem, transferência e retorno registram quem estava com o volume, onde e desde quando.',
    module: 'Custódia e conciliação física',
  },
  {
    title: 'Opera mesmo sem integração',
    text: 'O leitor funciona como teclado, a impressão sai do navegador e toda transição pode ser registrada à mão.',
    module: 'Etiquetas, leitura e impressão',
  },
  {
    title: 'Planeja rotas dentro da sua VPS',
    text: 'Roteirização manual ou automática, sem depender de serviço de mapas remoto.',
    module: 'Roteirização e romaneios',
  },
  {
    title: 'Trata exceções com responsável',
    text: 'Ocorrências entram em fila com prazo, dono e o que o cliente pode ver.',
    module: 'Ocorrências e comprovantes',
  },
  {
    title: 'Cobra pelo que foi feito',
    text: 'Tarifas reproduzíveis, fatura operacional e comissões calculadas a partir dos eventos da rota.',
    module: 'Financeiro e comissões',
  },
  {
    title: 'Isola cada empresa e cliente',
    text: 'Permissões por perfil, isolamento no banco de dados e trilha de auditoria em toda alteração.',
    module: 'Acesso e auditoria',
  },
];

const segments: { id: SegmentArtName; title: string; text: string }[] = [
  {
    id: 'urbana',
    title: 'Transportadoras urbanas',
    text: 'Coleta e entrega no mesmo dia, com várias equipes e romaneios por turno.',
  },
  {
    id: 'distribuicao',
    title: 'Operadores de distribuição',
    text: 'Vários depósitos, transferências entre bases e clientes com contratos próprios.',
  },
  {
    id: 'varejo',
    title: 'Varejo',
    text: 'Lojas e centros de distribuição que fazem a própria entrega local.',
  },
  {
    id: 'ecommerce',
    title: 'Comércio eletrônico',
    text: 'Pedidos importados em lote, rastreamento no portal e devoluções com custódia.',
  },
];

const installSteps = ['git clone <repositório> logiflow && cd logiflow', 'docker compose -f compose.yaml -f compose.prod.yaml up -d --wait'];

/** Landing do site institucional (TL-01-01). */
export function HomePage() {
  usePageMeta('home');
  return (
    <>
      <section className="lf-s-hero" aria-labelledby="hero-title">
        <HeroBackdrop />
        <div className="lf-s-container lf-s-hero-grid">
          <div className="lf-s-hero-copy">
            <p className="lf-s-eyebrow">TMS de código aberto para a última milha</p>
            <h1 id="hero-title" className="lf-s-display">
              Controle a operação, <em>da coleta à entrega</em>
            </h1>
            <p className="lf-s-lead">
              Coletas, custódia por volume, expedição conferida, entregas e conciliação em um só sistema, com um portal
              para a sua equipe e outro para os seus clientes.
            </p>
            <div className="lf-s-cta-row">
              <Link to="/demonstracao" className={buttonClass({ variant: 'primary' }, 'lf-s-btn-lg')}>
                Ver demonstração
                <Icon name="arrowRight" />
              </Link>
              <Link to="/documentacao" className={buttonClass({ variant: 'secondary' }, 'lf-s-btn-lg')}>
                Instalar o LogiFlow
              </Link>
            </div>
            <nav className="lf-s-portals" aria-label="Portais">
              <span>Já opera com o LogiFlow?</span>
              <Link to="/entrar">
                Portal administrativo <Icon name="chevronRight" size={14} />
              </Link>
              <Link to="/entrar">
                Portal do cliente <Icon name="chevronRight" size={14} />
              </Link>
            </nav>
          </div>
          <figure className="lf-s-hero-visual">
            <ExpeditionShot />
            <figcaption>Recorte do painel de expedição, renderizado com os componentes do produto e dados fictícios.</figcaption>
          </figure>
        </div>
      </section>

      <section className="lf-s-facts-band" aria-label="O LogiFlow em resumo">
        <ul className="lf-s-container lf-s-facts-list">
          {facts.map((f) => (
            <li key={f.value}>
              <span className="lf-s-fact-value">{f.value}</span>
              <span>{f.text}</span>
            </li>
          ))}
        </ul>
      </section>

      <section id="como-funciona" className="lf-s-section lf-s-section--surface" aria-labelledby="fluxo-title">
        <div className="lf-s-container">
          <header className="lf-s-section-head">
            <p className="lf-s-kicker">Como funciona</p>
            <h2 id="fluxo-title" className="lf-s-title">
              Cinco passos, uma única trilha
            </h2>
            <p className="lf-s-intro">
              Do pedido do cliente ao acerto do entregador, cada passo usa o registro do anterior. Nada é redigitado e
              toda mudança de posse fica rastreável.
            </p>
          </header>
          <ol className="lf-s-flow">
            {steps.map((s, i) => (
              <li key={s.id} className="lf-s-flow-step">
                <div className="lf-s-flow-marker">
                  <StepIcon name={s.id} />
                  <span className="lf-s-flow-num" aria-hidden="true">
                    {String(i + 1).padStart(2, '0')}
                  </span>
                </div>
                <h3>{s.title}</h3>
                <p>{s.text}</p>
                <ul className="lf-s-flow-items">
                  {s.items.map((it) => (
                    <li key={it}>{it}</li>
                  ))}
                </ul>
                <Link to={`/demonstracao#${s.demo}`} className="lf-s-more">
                  Ver {s.demoLabel}
                  <span className="lf-visually-hidden"> na demonstração (passo {s.title})</span>
                  <Icon name="arrowRight" size={14} />
                </Link>
              </li>
            ))}
          </ol>
        </div>
      </section>

      <section id="produto" className="lf-s-section" aria-labelledby="produto-title">
        <div className="lf-s-container">
          <header className="lf-s-section-head">
            <p className="lf-s-kicker">Produto</p>
            <h2 id="produto-title" className="lf-s-title">
              Feito para o chão do depósito e para a mesa do cliente
            </h2>
          </header>

          <div className="lf-s-feature">
            <div className="lf-s-feature-copy">
              <h3 className="lf-s-subtitle">O cliente acompanha sem precisar ligar</h3>
              <p>
                No portal do cliente, cada encomenda mostra eventos, previsão, ocorrências e comprovante. O cliente vê só o
                que é dele, com o papel definido pela própria equipe.
              </p>
              <ul className="lf-s-checks">
                <li>Solicitação de coletas e importação de encomendas</li>
                <li>Ocorrências, reentregas e devoluções com aprovação</li>
                <li>Comprovantes, faturas e relatórios para baixar</li>
              </ul>
            </div>
            <div className="lf-s-feature-visual">
              <ShotChrome portal="Portal do cliente" trail={['Encomendas', tracking.order]}>
                <div className="lf-s-shot-head">
                  <div>
                    <p className="lf-s-shot-title">
                      Encomenda <code>{tracking.order}</code>
                    </p>
                    <p className="lf-s-shot-sub">Previsão: {tracking.promise}</p>
                  </div>
                </div>
                <Timeline events={tracking.events} label={`Eventos da encomenda ${tracking.order} (fictícia)`} />
              </ShotChrome>
            </div>
          </div>

          <div className="lf-s-feature lf-s-feature--reverse">
            <div className="lf-s-feature-copy">
              <h3 className="lf-s-subtitle">A gestão enxerga o dia enquanto ele acontece</h3>
              <p>
                O painel junta indicadores com definição clara, a fila do que precisa de ação e o ritmo de entregas por
                hora. Cada número leva à lista que o explica.
              </p>
              <ul className="lf-s-checks">
                <li>SLA por cliente, serviço e área</li>
                <li>Fila de pendências com responsável e prazo</li>
                <li>Relatórios e exportações dentro do seu escopo</li>
              </ul>
            </div>
            <div className="lf-s-feature-visual">
              <ShotChrome trail={['Início', 'Painel']}>
                <MetricStrip metrics={dashboardMetrics.slice(0, 2)} />
                <DeliveriesChart />
              </ShotChrome>
            </div>
          </div>

          <ul className="lf-s-benefits">
            {benefits.map((b) => (
              <li key={b.title}>
                <h3>{b.title}</h3>
                <p>{b.text}</p>
                <span className="lf-s-module">{b.module}</span>
              </li>
            ))}
          </ul>
        </div>
      </section>

      <section id="segmentos" className="lf-s-section lf-s-section--surface" aria-labelledby="segmentos-title">
        <div className="lf-s-container">
          <header className="lf-s-section-head lf-s-section-head--split">
            <div>
              <p className="lf-s-kicker">Segmentos</p>
              <h2 id="segmentos-title" className="lf-s-title">
                Para quem entrega na cidade
              </h2>
            </div>
            <p className="lf-s-intro">
              Uma instalação atende várias empresas, cada uma com filiais, depósitos e clientes isolados entre si.
            </p>
          </header>
          <ul className="lf-s-segments">
            {segments.map((s) => (
              <li key={s.id}>
                <SegmentArt name={s.id} />
                <h3>{s.title}</h3>
                <p>{s.text}</p>
              </li>
            ))}
          </ul>
        </div>
      </section>

      <section id="codigo-aberto" className="lf-s-section lf-s-section--deep" aria-labelledby="oss-title">
        <div className="lf-s-container lf-s-oss">
          <div className="lf-s-oss-copy">
            <p className="lf-s-kicker">Código aberto</p>
            <h2 id="oss-title" className="lf-s-title">
              Seu servidor, seu código, <em>suas regras</em>
            </h2>
            <p className="lf-s-intro">
              O LogiFlow é software livre sob a licença AGPL-3.0. Você instala na sua VPS, adapta ao seu processo e mantém
              os dados da operação sob o seu controle.
            </p>
            <ul className="lf-s-oss-points">
              <li>
                <strong>Licença AGPL-3.0.</strong> Quem oferece o sistema pela rede também oferece o código-fonte
                correspondente.
              </li>
              <li>
                <strong>Implantação documentada.</strong> O guia de Docker Compose, variáveis, backup e atualização fica no
                próprio repositório.
              </li>
              <li>
                <strong>Versão rastreável.</strong> O rodapé identifica a versão publicada e o código exato que a gerou.
              </li>
            </ul>
            <div className="lf-s-cta-row">
              <a href={site.sourceUrl} className={buttonClass({ variant: 'secondary' }, 'lf-s-btn-lg lf-s-btn-inverse')}>
                Código no GitHub
                <Icon name="external" />
              </a>
              <Link to="/licenca" className="lf-s-more lf-s-more--inverse">
                Licença e avisos de terceiros
                <Icon name="arrowRight" size={14} />
              </Link>
            </div>
          </div>
          <div className="lf-s-oss-visual">
            <SourceArt />
            <div className="lf-s-terminal" role="group" aria-labelledby="terminal-title">
              <p className="lf-s-terminal-title" id="terminal-title">
                Instalação em uma VPS
              </p>
              <pre>
                <code>
                  {installSteps.map((c) => (
                    <span key={c} className="lf-s-terminal-line">
                      <span className="lf-s-prompt" aria-hidden="true">
                        ${' '}
                      </span>
                      {c}
                      {'\n'}
                    </span>
                  ))}
                </code>
              </pre>
              <p className="lf-s-terminal-note">
                Passo a passo completo em <Link to="/documentacao#instalacao">Documentação › Instalação</Link>.
              </p>
            </div>
          </div>
        </div>
      </section>

      <section className="lf-s-section lf-s-closing" aria-labelledby="fechamento-title">
        <div className="lf-s-container lf-s-closing-inner">
          <h2 id="fechamento-title" className="lf-s-title">
            Veja um dia de operação, <em>sem cadastro</em>
          </h2>
          <p className="lf-s-intro">
            A demonstração alterna painel, expedição, rastreamento do cliente e devolução com dados fictícios. Funciona
            pelo teclado e nada é gravado.
          </p>
          <div className="lf-s-cta-row">
            <Link to="/demonstracao" className={buttonClass({ variant: 'primary' }, 'lf-s-btn-lg')}>
              Abrir a demonstração
              <Icon name="arrowRight" />
            </Link>
            <Link to="/perguntas" className={buttonClass({ variant: 'ghost' }, 'lf-s-btn-lg')}>
              Perguntas frequentes
            </Link>
          </div>
        </div>
      </section>
    </>
  );
}
