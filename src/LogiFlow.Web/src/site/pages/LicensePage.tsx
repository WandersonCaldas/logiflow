import { Link } from 'react-router';
import { buttonClass } from '../../components/Button';
import { Icon } from '../../components/Icon';
import pkg from '../../../package.json';
import { site, sourceRefLabel } from '../config';
import { usePageMeta } from '../seo';

/** Componentes de terceiros distribuídos no frontend (conferidos contra node_modules em site.test.ts). */
export const thirdParty: { name: string; pkg: keyof typeof pkg.dependencies; license: string; use: string; text?: string }[] = [
  { name: 'React e React DOM', pkg: 'react', license: 'MIT', use: 'Interface' },
  { name: 'React Router', pkg: 'react-router', license: 'MIT', use: 'Navegação' },
  { name: 'TanStack Query', pkg: '@tanstack/react-query', license: 'MIT', use: 'Dados dos portais' },
  { name: 'Inter', pkg: '@fontsource/inter', license: 'OFL-1.1', use: 'Fonte da interface', text: '/licencas/OFL-inter.txt' },
  { name: 'Instrument Serif', pkg: '@fontsource/instrument-serif', license: 'OFL-1.1', use: 'Fonte dos títulos do site', text: '/licencas/OFL-instrument-serif.txt' },
  { name: 'IBM Plex Mono', pkg: '@fontsource/ibm-plex-mono', license: 'OFL-1.1', use: 'Fonte de códigos', text: '/licencas/OFL-ibm-plex-mono.txt' },
];

/** Licença e código-fonte (RNF-18): AGPL-3.0, código correspondente à versão buildada e avisos de terceiros. */
export function LicensePage() {
  usePageMeta('license');
  return (
    <div className="lf-s-page">
      <header className="lf-s-page-head lf-s-container">
        <p className="lf-s-kicker">Licença e código-fonte</p>
        <h1 className="lf-s-display lf-s-display--page">Software livre, de ponta a ponta</h1>
        <p className="lf-s-lead">
          O LogiFlow é distribuído sob a GNU Affero General Public License, versão 3 (AGPL-3.0). Você pode usar, estudar,
          modificar e redistribuir o sistema.
        </p>
      </header>

      <div className="lf-s-container lf-s-prose">
        <section aria-labelledby="lc-versao" className="lf-s-source-card">
          <h2 id="lc-versao" className="lf-s-subtitle">
            Código-fonte correspondente a esta versão
          </h2>
          <dl className="lf-s-facts lf-s-facts--inline">
            <div>
              <dt>Versão publicada</dt>
              <dd className="lf-mono">{site.version}</dd>
            </div>
            <div>
              <dt>Referência do código</dt>
              <dd className="lf-mono">{sourceRefLabel()}</dd>
            </div>
            <div>
              <dt>Repositório</dt>
              <dd>
                <a href={site.sourceUrl}>{site.sourceUrl.replace(/^https?:\/\//, '')}</a>
              </dd>
            </div>
          </dl>
          <div className="lf-s-cta-row">
            <a href={site.sourceTreeUrl} className={buttonClass({ variant: 'primary' })}>
              Abrir o código desta versão
              <Icon name="external" />
            </a>
            <a href="/licencas/LICENSE.txt" className={buttonClass({ variant: 'secondary' })}>
              Texto completo da licença
            </a>
          </div>
        </section>

        <section aria-labelledby="lc-resumo">
          <h2 id="lc-resumo" className="lf-s-subtitle">
            O que a AGPL-3.0 garante e pede
          </h2>
          <ul className="lf-s-defs">
            <li>
              <strong>Liberdade de uso:</strong> qualquer pessoa ou empresa pode executar o LogiFlow, inclusive
              comercialmente.
            </li>
            <li>
              <strong>Código para quem usa pela rede:</strong> quem oferece uma versão modificada a usuários pela rede deve
              oferecer a eles o código-fonte correspondente, sob a mesma licença.
            </li>
            <li>
              <strong>Avisos preservados:</strong> redistribuições mantêm a licença, os avisos de direitos autorais e os
              avisos de terceiros.
            </li>
            <li>
              <strong>Sem garantia:</strong> o software é fornecido como está, nos termos das seções 15 e 16 da licença.
            </li>
          </ul>
          <p className="lf-s-small">
            Este resumo não substitui a licença. Vale o <a href="/licencas/LICENSE.txt">texto oficial da AGPL-3.0</a>, também
            presente no arquivo LICENSE na raiz do repositório.
          </p>
        </section>

        <section id="terceiros" aria-labelledby="lc-terceiros">
          <h2 id="lc-terceiros" className="lf-s-subtitle">
            Avisos de terceiros e fontes
          </h2>
          <p>
            O site e os portais incluem componentes de terceiros com licenças compatíveis. As fontes são auto-hospedadas e
            redistribuídas sob a SIL Open Font License 1.1.
          </p>
          <div className="lf-s-table-scroll" role="region" aria-label="Componentes de terceiros do frontend" tabIndex={0}>
          <table className="lf-table lf-s-prose-table">
            <caption className="lf-visually-hidden">Componentes de terceiros do frontend</caption>
            <thead>
              <tr>
                <th scope="col">Componente</th>
                <th scope="col">Versão</th>
                <th scope="col">Licença</th>
                <th scope="col">Uso</th>
              </tr>
            </thead>
            <tbody>
              {thirdParty.map((t) => (
                <tr key={t.pkg}>
                  <th scope="row">{t.name}</th>
                  <td className="lf-mono">{pkg.dependencies[t.pkg]}</td>
                  <td>{t.text ? <a href={t.text}>{t.license}<span className="lf-visually-hidden"> ({t.name})</span></a> : t.license}</td>
                  <td>{t.use}</td>
                </tr>
              ))}
            </tbody>
          </table>
          </div>
          <p>
            A lista completa, com dependências indiretas e o texto de cada licença, está em{' '}
            <a href="/licencas/terceiros.txt">avisos de terceiros (texto)</a>. Dependências do servidor acompanham o
            código-fonte de cada versão.
          </p>
        </section>

        <p className="lf-s-small">
          Dúvidas sobre licenciamento? Veja as <Link to="/perguntas#licenca">perguntas frequentes</Link>.
        </p>
      </div>
    </div>
  );
}
