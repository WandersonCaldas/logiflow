import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { buttonClass } from '../../components/Button';
import { usePageMeta, type PageKey } from '../seo';

function ErrorLayout({ meta, code, title, children, actions }: { meta: PageKey; code: string; title: string; children: ReactNode; actions: ReactNode }) {
  usePageMeta(meta);
  return (
    <div className="lf-s-container lf-s-error">
      <svg className="lf-s-error-art" viewBox="0 0 240 120" aria-hidden="true" focusable="false">
        <path d="M24 92h56a16 16 0 0 0 16-16V52a16 16 0 0 1 16-16h40" fill="none" stroke="currentColor" strokeWidth="1.5" strokeDasharray="2 7" strokeLinecap="round" />
        <circle cx="18" cy="92" r="7" fill="none" stroke="currentColor" strokeWidth="1.5" />
        <path d="M164 26l20 20M184 26l-20 20" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />
      </svg>
      <p className="lf-s-error-code">{code}</p>
      <h1 className="lf-s-display lf-s-display--page">{title}</h1>
      <div className="lf-s-lead">{children}</div>
      <div className="lf-s-cta-row">{actions}</div>
      <p className="lf-s-small">
        Precisa de ajuda? Consulte a <Link to="/documentacao">documentação</Link> ou as <Link to="/perguntas">perguntas frequentes</Link>.
      </p>
    </div>
  );
}

/** 404 do site: endereço inexistente, com saída para o início e para a demonstração. */
export function SiteNotFoundPage() {
  return (
    <ErrorLayout
      meta="notFound"
      code="404 · Não encontrado"
      title="Não encontramos esta página."
      actions={
        <>
          <Link to="/" className={buttonClass({ variant: 'primary' })}>
            Ir para o início
          </Link>
          <Link to="/demonstracao" className={buttonClass({ variant: 'secondary' })}>
            Ver demonstração
          </Link>
        </>
      }
    >
      <p>O endereço pode ter mudado ou foi digitado com erro. Se você seguiu um link deste site, ele está desatualizado.</p>
    </ErrorLayout>
  );
}

/** 403 público: o servidor recusou o endereço. Sem dados da sessão; aponta a entrada nos portais. */
export function SiteForbiddenPage() {
  return (
    <ErrorLayout
      meta="forbidden"
      code="403 · Acesso restrito"
      title="Este endereço não está disponível para você."
      actions={
        <>
          <Link to="/entrar" className={buttonClass({ variant: 'primary' })}>
            Entrar nos portais
          </Link>
          <Link to="/" className={buttonClass({ variant: 'secondary' })}>
            Ir para o início
          </Link>
        </>
      }
    >
      <p>
        O conteúdo exige permissão. Se você tem uma conta, entre e escolha o contexto de trabalho; se precisa de acesso,
        fale com o administrador da sua empresa.
      </p>
    </ErrorLayout>
  );
}

/** Indisponível: falha temporária do servidor. Página estática, sem depender da API. */
export function SiteUnavailablePage() {
  return (
    <ErrorLayout
      meta="unavailable"
      code="503 · Indisponível"
      title="O LogiFlow está indisponível no momento."
      actions={
        <>
          <a href="/" className={buttonClass({ variant: 'primary' })}>
            Voltar ao início
          </a>
          <Link to="/documentacao" className={buttonClass({ variant: 'secondary' })}>
            Ver documentação
          </Link>
        </>
      }
    >
      <p>
        O serviço pode estar em manutenção ou sobrecarregado. Nenhuma informação foi perdida: aguarde alguns instantes e
        tente de novo. Se o problema continuar, avise o responsável pela instalação.
      </p>
    </ErrorLayout>
  );
}
