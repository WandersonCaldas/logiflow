import { useRef, useSyncExternalStore, type KeyboardEvent, type ReactNode } from 'react';
import { Link, useLocation, useNavigate } from 'react-router';
import { buttonClass } from '../../components/Button';
import { Icon } from '../../components/Icon';
import { usePageMeta } from '../seo';
import { DemoDashboard, DemoExpedition, DemoReturn, DemoTracking } from '../ui';

interface View {
  id: string;
  label: string;
  portal: string;
  render: () => ReactNode;
  description: ReactNode;
}

export const demoViews: View[] = [
  {
    id: 'painel',
    label: 'Painel',
    portal: 'Administrativo',
    render: () => <DemoDashboard />,
    description: (
      <>
        <p>
          O painel abre o dia da gestão. A faixa de indicadores mostra encomendas do dia, entregas no prazo, ocorrências
          abertas e volumes em custódia, cada um com definição fixa e ligado à lista que o compõe.
        </p>
        <p>
          A fila de ação reúne o que precisa de alguém agora: um endereço incompleto que vai estourar o SLA, a divergência
          de conferência do romaneio RM-24122 e uma coleta sem confirmação. O gráfico compara entregas concluídas e
          planejadas por faixa horária; a mesma informação está disponível em tabela.
        </p>
      </>
    ),
  },
  {
    id: 'expedicao',
    label: 'Expedição',
    portal: 'Administrativo',
    render: () => <DemoExpedition />,
    description: (
      <>
        <p>
          Na expedição do Depósito Centro, cada romaneio lista as paradas e os volumes que precisam sair. O conferente lê
          as etiquetas na doca; o leitor funciona como teclado e a digitação manual tem a mesma validação.
        </p>
        <p>
          O romaneio RM-24122 está com divergência: o volume VOL-77291-3 foi lido mas não pertence à carga. O sistema
          bloqueia a saída até a divergência ser resolvida e registra quem conferiu, quando e em qual doca.
        </p>
      </>
    ),
  },
  {
    id: 'rastreamento',
    label: 'Rastreamento do cliente',
    portal: 'Cliente',
    render: () => <DemoTracking />,
    description: (
      <>
        <p>
          No portal do cliente, a Loja Fictícia acompanha a encomenda ENC-004812 sem ligar para a transportadora. A
          cronologia mostra coleta, recebimento no depósito e saída para entrega, com a parada atual do romaneio.
        </p>
        <p>
          O cliente vê apenas as próprias encomendas e somente os dados que pode ver: o nome do destinatário aparece
          abreviado e o comprovante é publicado depois da baixa.
        </p>
      </>
    ),
  },
  {
    id: 'devolucao',
    label: 'Devolução',
    portal: 'Administrativo',
    render: () => <DemoReturn />,
    description: (
      <>
        <p>
          Depois de três tentativas sem sucesso, a encomenda ENC-004377 voltou ao depósito no fechamento da rota. O cliente
          autorizou a devolução ao remetente e a coleta de devolução foi agendada.
        </p>
        <p>
          A cadeia de custódia mostra cada mudança de posse até agora. O volume continua no Depósito Centro, na prateleira
          R-04, e a operação sabe há quanto tempo ele está lá.
        </p>
      </>
    ),
  },
];

const noSubscribe = () => () => {};

/** `false` no prerender e na hidratação, `true` depois: evita divergência entre o HTML estático e o cliente. */
function useHydrated(): boolean {
  return useSyncExternalStore(
    noSubscribe,
    () => true,
    () => false,
  );
}

/**
 * Demonstração interativa (TL-01-02): abas com ativação automática por setas, Home e End; dados fictícios locais e
 * somente leitura; descrição textual da operação abaixo do painel. O fragmento da URL (#expedicao) seleciona a aba.
 */
export function DemoPage() {
  usePageMeta('demo');
  const { hash } = useLocation();
  const navigate = useNavigate();
  const hydrated = useHydrated();
  const tabs = useRef<(HTMLButtonElement | null)[]>([]);
  // A aba ativa vem do fragmento da URL; no HTML prerenderizado (e na hidratação) é sempre a primeira.
  const active = hydrated ? Math.max(0, demoViews.findIndex((v) => `#${v.id}` === hash)) : 0;

  const select = (i: number, focus: boolean) => {
    const n = (i + demoViews.length) % demoViews.length;
    void navigate({ hash: demoViews[n]?.id ?? '' }, { replace: true, preventScrollReset: true });
    if (focus) tabs.current[n]?.focus();
  };

  const onKeyDown = (e: KeyboardEvent<HTMLButtonElement>) => {
    const keys: Record<string, number> = { ArrowRight: active + 1, ArrowDown: active + 1, ArrowLeft: active - 1, ArrowUp: active - 1, Home: 0, End: demoViews.length - 1 };
    const next = keys[e.key];
    if (next === undefined) return;
    e.preventDefault();
    select(next, true);
  };

  return (
    <div className="lf-s-page">
      <header className="lf-s-page-head lf-s-container">
        <p className="lf-s-kicker">Demonstração interativa</p>
        <h1 className="lf-s-display lf-s-display--page">Um dia de operação, com dados fictícios</h1>
        <p className="lf-s-lead">
          Alterne entre as telas do portal administrativo e do portal do cliente. Tudo é somente leitura e roda no seu
          navegador, sem conta e sem chamadas ao servidor.
        </p>
        <p className="lf-s-notice">
          <Icon name="info" />
          <span>
            <strong>Demonstração.</strong> Empresas, encomendas, pessoas e endereços são fictícios.
          </span>
        </p>
      </header>

      <section className="lf-s-container lf-s-demo" aria-label="Telas da demonstração">
        <div className="lf-s-tabs" role="tablist" aria-label="Telas da demonstração" aria-orientation="horizontal">
          {demoViews.map((v, i) => (
            <button
              key={v.id}
              ref={(el) => {
                tabs.current[i] = el;
              }}
              type="button"
              role="tab"
              id={`tab-${v.id}`}
              aria-selected={active === i}
              aria-controls={`painel-${v.id}`}
              tabIndex={active === i ? 0 : -1}
              className="lf-s-tab"
              onClick={() => select(i, false)}
              onKeyDown={onKeyDown}
            >
              <span className="lf-s-tab-portal">{v.portal}</span>
              <span className="lf-s-tab-label">{v.label}</span>
            </button>
          ))}
        </div>
        <p className="lf-s-hint-keys">Use as setas para trocar de tela e Tab para entrar no conteúdo.</p>
        {demoViews.map((v, i) => (
          <div
            key={v.id}
            role="tabpanel"
            id={`painel-${v.id}`}
            aria-labelledby={`tab-${v.id}`}
            hidden={active !== i}
            tabIndex={0}
            className="lf-s-tabpanel"
          >
            <h2 className="lf-visually-hidden">
              {v.label} ({v.portal === 'Cliente' ? 'portal do cliente' : 'portal administrativo'})
            </h2>
            <div className="lf-s-demo-frame">{v.render()}</div>
            <div className="lf-s-demo-text">
              <h3 className="lf-s-subtitle">O que acontece nesta tela</h3>
              {v.description}
            </div>
          </div>
        ))}
      </section>

      <section className="lf-s-container lf-s-page-cta" aria-labelledby="demo-proximo">
        <h2 id="demo-proximo" className="lf-s-subtitle">
          Quer rodar com a sua operação?
        </h2>
        <p>Instale em uma VPS com Docker Compose e cadastre a primeira empresa em poucos minutos.</p>
        <div className="lf-s-cta-row">
          <Link to="/documentacao#instalacao" className={buttonClass({ variant: 'primary' })}>
            Ver guia de instalação
          </Link>
          <Link to="/perguntas" className={buttonClass({ variant: 'secondary' })}>
            Perguntas frequentes
          </Link>
        </div>
      </section>
    </div>
  );
}
