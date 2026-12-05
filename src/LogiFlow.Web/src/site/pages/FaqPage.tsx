import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { site } from '../config';
import { usePageMeta } from '../seo';

const groups: { id: string; title: string; items: { q: string; a: ReactNode }[] }[] = [
  {
    id: 'hospedagem',
    title: 'Hospedagem',
    items: [
      {
        q: 'Onde o LogiFlow fica hospedado?',
        a: (
          <p>
            Na infraestrutura de quem o instala. O LogiFlow é distribuído como código-fonte e roda com Docker Compose em uma
            VPS Linux. Não há serviço central da equipe do projeto guardando os dados da sua operação.
          </p>
        ),
      },
      {
        q: 'Preciso de serviços externos de mapas, e-mail ou SMS?',
        a: (
          <p>
            Não para operar. Planejamento de rotas, impressão e registro de entregas funcionam dentro da VPS. O envio de
            e-mail é opcional e só é ativado quando a instalação configura um servidor SMTP.
          </p>
        ),
      },
      {
        q: 'Uma instalação atende mais de uma empresa?',
        a: (
          <p>
            Sim. Cada empresa tem filiais, depósitos, clientes e usuários próprios, isolados no banco de dados, nos arquivos
            e nas consultas.
          </p>
        ),
      },
    ],
  },
  {
    id: 'licenca',
    title: 'Licença',
    items: [
      {
        q: 'Posso usar o LogiFlow na minha empresa sem pagar licença?',
        a: (
          <p>
            Sim. O LogiFlow é software livre sob a <Link to="/licenca">GNU Affero General Public License, versão 3</Link>.
            Você pode usar, estudar, modificar e redistribuir.
          </p>
        ),
      },
      {
        q: 'O que a AGPL-3.0 exige se eu modificar o sistema?',
        a: (
          <p>
            Se você oferece uma versão modificada para usuários pela rede, precisa oferecer a eles o código-fonte
            correspondente dessa versão, sob a mesma licença. O rodapé deste site mostra a versão publicada e o link para o
            código que a gerou.
          </p>
        ),
      },
    ],
  },
  {
    id: 'portais',
    title: 'Portais',
    items: [
      {
        q: 'Qual a diferença entre os dois portais?',
        a: (
          <p>
            O portal administrativo é da transportadora: operação, cadastros, financeiro, indicadores e administração. O
            portal do cliente é de quem contrata: solicitar coletas, importar encomendas, acompanhar ocorrências e baixar
            comprovantes e faturas.
          </p>
        ),
      },
      {
        q: 'Como o meu cliente recebe acesso?',
        a: (
          <p>
            A transportadora habilita o cliente e convida o primeiro usuário, que depois gerencia a própria equipe. Depois de
            entrar, cada pessoa escolhe o contexto de trabalho, como empresa e filial ou empresa e cliente.
          </p>
        ),
      },
    ],
  },
  {
    id: 'rastreamento',
    title: 'Rastreamento',
    items: [
      {
        q: 'Existe uma página pública de rastreamento?',
        a: (
          <p>
            Não. O acompanhamento das encomendas fica no portal do cliente, com login, para que cada cliente veja apenas o
            que é dele. O site público não consulta dados da operação.
          </p>
        ),
      },
      {
        q: 'O sistema acompanha o entregador por GPS?',
        a: (
          <p>
            Não. O rastreamento é feito por eventos: leituras de volume, saída da rota, tentativas, ocorrências e
            comprovantes, registrados pela equipe ou no fechamento da rota.
          </p>
        ),
      },
    ],
  },
  {
    id: 'impressao',
    title: 'Impressão e leitura',
    items: [
      {
        q: 'Quais documentos posso imprimir?',
        a: (
          <p>
            Etiquetas de volume no formato 100×150 mm ou em folha A4, minutas, romaneios, comprovantes e faturas. O
            navegador gera o PDF e cada documento traz versão e código de conferência.
          </p>
        ),
      },
      {
        q: 'Preciso de um leitor de código de barras específico?',
        a: (
          <p>
            Não. Leitores que funcionam como teclado servem, e a digitação manual tem a mesma validação para os dias em que
            o leitor falhar.
          </p>
        ),
      },
    ],
  },
];

/** Perguntas frequentes (TL-01-04): acordeões semânticos com `<details>` e link para o aviso de privacidade. */
export function FaqPage() {
  usePageMeta('faq');
  return (
    <div className="lf-s-page">
      <header className="lf-s-page-head lf-s-container">
        <p className="lf-s-kicker">Perguntas frequentes</p>
        <h1 className="lf-s-display lf-s-display--page">O que costumam perguntar</h1>
        <p className="lf-s-lead">Hospedagem, licença, portais, rastreamento e impressão, em respostas curtas.</p>
      </header>
      <div className="lf-s-container lf-s-doc-layout">
        <nav className="lf-s-doc-aside" aria-label="Temas">
          <p className="lf-s-aside-title">Temas</p>
          <ul className="lf-s-shortcuts lf-s-shortcuts--plain">
            {groups.map((g) => (
              <li key={g.id}>
                <a href={`#${g.id}`}>{g.title}</a>
              </li>
            ))}
            <li>
              <Link to="/privacidade">Aviso de privacidade</Link>
            </li>
          </ul>
        </nav>
        <div className="lf-s-doc-main">
          {groups.map((g) => (
            <section key={g.id} id={g.id} aria-labelledby={`${g.id}-title`} className="lf-s-faq-group">
              <h2 id={`${g.id}-title`} className="lf-s-subtitle">
                {g.title}
              </h2>
              {g.items.map((item) => (
                <details key={item.q} className="lf-s-faq">
                  <summary>
                    <span>{item.q}</span>
                  </summary>
                  <div className="lf-s-faq-body">{item.a}</div>
                </details>
              ))}
            </section>
          ))}
          <section aria-labelledby="privacidade-title" className="lf-s-faq-group">
            <h2 id="privacidade-title" className="lf-s-subtitle">
              Privacidade
            </h2>
            <p>
              Saiba como esta instalação trata dados pessoais no <Link to="/privacidade">aviso de privacidade</Link>. Para
              outras dúvidas, escreva para <a href={`mailto:${site.contactEmail}`}>{site.contactEmail}</a>.
            </p>
          </section>
        </div>
      </div>
    </div>
  );
}
