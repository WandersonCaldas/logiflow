import { Icon } from '../../components/Icon';
import { site } from '../config';
import { usePageMeta } from '../seo';

const purposes = [
  ['Executar coletas e entregas', 'Endereço e contato do destinatário, usados só para a operação.'],
  ['Dar acesso aos portais', 'Conta, sessão, perfil e registros de segurança das pessoas usuárias.'],
  ['Comprovar a entrega', 'Evidências como recebedor, documento e fotos, com acesso restrito.'],
  ['Faturar e acertar serviços', 'Dados de cobrança dos clientes e remuneração dos entregadores, sem contatos de destinatários.'],
  ['Manter trilha e segurança', 'Auditoria de alterações, prevenção a fraudes e resposta a incidentes.'],
];

const data = [
  ['Pessoas usuárias', 'nome, e-mail, perfil, contexto de trabalho, registros de acesso'],
  ['Destinatários', 'nome, endereço, telefone ou e-mail de contato informados pelo cliente'],
  ['Entregadores', 'nome, documento, disponibilidade, rotas e acertos'],
  ['Evidências', 'nome e documento de quem recebeu, fotos e observações da entrega'],
];

const retention = [
  ['Dados operacionais e evidências', 'pelo prazo definido pelo controlador para cada categoria e, depois, descartados ou anonimizados'],
  ['Arquivos de exportação e importação', 'expiram automaticamente após o prazo técnico da instalação'],
  ['Auditoria e segurança', 'retidos com acesso separado, pelo prazo necessário à integridade e às obrigações legais'],
  ['Backups', 'expiram pela política de backup; na restauração, os descartes aprovados são reaplicados'],
];

/** Aviso de privacidade (TL-01-05). Conteúdo estático da implantação, sem formulário público. */
export function PrivacyPage() {
  usePageMeta('privacy');
  return (
    <div className="lf-s-page">
      <header className="lf-s-page-head lf-s-container">
        <p className="lf-s-kicker">Aviso de privacidade</p>
        <h1 className="lf-s-display lf-s-display--page">Como esta instalação trata dados pessoais</h1>
        <p className="lf-s-lead">
          Este aviso cobre o site e os portais desta instalação do LogiFlow, conforme a Lei Geral de Proteção de Dados
          (Lei 13.709/2018).
        </p>
        <p className="lf-s-notice">
          <Icon name="info" />
          <span>
            <strong>Modelo padrão do LogiFlow.</strong> O controlador desta instalação revisa e publica a versão definitiva
            com seus prazos e canais.
          </span>
        </p>
      </header>

      <div className="lf-s-container lf-s-prose">
        <section aria-labelledby="pv-controlador">
          <h2 id="pv-controlador" className="lf-s-subtitle">
            Quem é o controlador
          </h2>
          <dl className="lf-s-facts lf-s-facts--inline">
            <div>
              <dt>Controlador</dt>
              <dd>{site.privacyController}</dd>
            </div>
            <div>
              <dt>Canal do titular</dt>
              <dd>
                <a href={`mailto:${site.privacyEmail}`}>{site.privacyEmail}</a>
              </dd>
            </div>
          </dl>
          <p>
            A transportadora que opera esta instalação decide finalidades, bases legais e prazos. Os clientes que usam o
            portal informam os dados de destinatários necessários às entregas.
          </p>
        </section>

        <section aria-labelledby="pv-site">
          <h2 id="pv-site" className="lf-s-subtitle">
            Este site
          </h2>
          <p>
            As páginas públicas não têm formulários, não usam cookies de publicidade nem ferramentas de análise de
            terceiros e não consultam dados da operação. Os registros técnicos do servidor web servem à segurança e à
            disponibilidade.
          </p>
        </section>

        <section aria-labelledby="pv-finalidades">
          <h2 id="pv-finalidades" className="lf-s-subtitle">
            Finalidades
          </h2>
          <div className="lf-s-table-scroll" role="region" aria-label="Finalidades e dados usados" tabIndex={0}>
          <table className="lf-table lf-s-prose-table">
            <caption className="lf-visually-hidden">Finalidades e dados usados</caption>
            <thead>
              <tr>
                <th scope="col">Finalidade</th>
                <th scope="col">O que é usado</th>
              </tr>
            </thead>
            <tbody>
              {purposes.map(([p, d]) => (
                <tr key={p}>
                  <th scope="row">{p}</th>
                  <td>{d}</td>
                </tr>
              ))}
            </tbody>
          </table>
          </div>
        </section>

        <section aria-labelledby="pv-dados">
          <h2 id="pv-dados" className="lf-s-subtitle">
            Dados tratados
          </h2>
          <ul className="lf-s-defs">
            {data.map(([who, what]) => (
              <li key={who}>
                <strong>{who}:</strong> {what}.
              </li>
            ))}
          </ul>
          <p>O sistema aplica minimização: o cliente vê dados abreviados de destinatários e extratos não trazem contatos.</p>
        </section>

        <section aria-labelledby="pv-retencao">
          <h2 id="pv-retencao" className="lf-s-subtitle">
            Retenção
          </h2>
          <ul className="lf-s-defs">
            {retention.map(([what, how]) => (
              <li key={what}>
                <strong>{what}:</strong> {how}.
              </li>
            ))}
          </ul>
        </section>

        <section aria-labelledby="pv-destinatarios">
          <h2 id="pv-destinatarios" className="lf-s-subtitle">
            Com quem os dados são compartilhados
          </h2>
          <p>
            Com as pessoas autorizadas da transportadora e do cliente, dentro do escopo de cada perfil; com o provedor da
            infraestrutura onde a instalação roda; e com o servidor de e-mail, somente se a instalação ativar o envio. Não
            há venda nem compartilhamento para publicidade.
          </p>
        </section>

        <section aria-labelledby="pv-direitos">
          <h2 id="pv-direitos" className="lf-s-subtitle">
            Seus direitos
          </h2>
          <p>
            Você pode pedir confirmação de tratamento, acesso, correção, anonimização, portabilidade e informação sobre
            compartilhamento. Escreva para <a href={`mailto:${site.privacyEmail}`}>{site.privacyEmail}</a>. O controlador
            confirma sua identidade antes de responder e registra o atendimento.
          </p>
        </section>
      </div>
    </div>
  );
}
