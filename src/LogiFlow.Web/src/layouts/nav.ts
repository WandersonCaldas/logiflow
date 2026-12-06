import type { IconName } from '../components/Icon';
import type { Portal } from '../api/types';

export interface NavItem {
  label: string;
  to: string;
  icon: IconName;
  /** Capacidades que tornam o item visível (qualquer uma). Vazio: sempre visível. */
  any: readonly string[];
  /** Prefixo que mantém o item ativo dentro das fichas e abas. */
  match?: string;
  /** Destino alternativo quando falta a capacidade principal. */
  fallback?: { cap: string; to: string };
  /** A tela aceita o filtro `q` (pesquisa do cabeçalho). */
  searchable?: boolean;
}

export interface NavGroup {
  id: string;
  label: string;
  items: NavItem[];
}

/** Navegação do portal administrativo (design.md · Casca dos portais). Itens de pacotes futuros entram aqui. */
export const adminNav: NavGroup[] = [
  { id: 'inicio', label: 'Início', items: [{ label: 'Painel', to: '/admin', icon: 'home', any: [] }] },
  {
    id: 'administracao',
    label: 'Administração',
    items: [
      { label: 'Empresa', to: '/admin/estrutura/empresa', icon: 'building', any: ['organizacao.read'] },
      { label: 'Filiais', to: '/admin/estrutura/filiais', icon: 'branch', any: ['organizacao.read-branches'], searchable: true },
      { label: 'Depósitos', to: '/admin/estrutura/depositos', icon: 'warehouse', any: ['organizacao.read-depots'], searchable: true },
      {
        label: 'Usuários e Perfis',
        to: '/admin/acessos/usuarios',
        icon: 'users',
        any: ['acesso.read', 'acesso.read-roles'],
        match: '/admin/acessos',
        fallback: { cap: 'acesso.read', to: '/admin/acessos/perfis' },
        searchable: true,
      },
      // PK-12 · M24 · Auditoria e Privacidade
      { label: 'Auditoria', to: '/admin/administracao/auditoria', icon: 'shield', any: ['auditoria.read'], searchable: true },
      { label: 'Privacidade', to: '/admin/administracao/privacidade', icon: 'idCard', any: ['auditoria.read-privacy'], searchable: true },
    ],
  },
];

export const clientNav: NavGroup[] = [
  { id: 'inicio', label: 'Início', items: [{ label: 'Painel', to: '/cliente', icon: 'home', any: [] }] },
  {
    id: 'equipe',
    label: 'Conta da empresa',
    items: [{ label: 'Equipe', to: '/cliente/equipe', icon: 'users', any: ['acesso.read-team'], searchable: true }],
  },
];

// ---- PK-03 · Cadastros (M04/M05/M06) e Configurações (M25/M20) ----
adminNav.splice(1, 0, {
  id: 'cadastros',
  label: 'Cadastros',
  items: [
    { label: 'Clientes', to: '/admin/cadastros/clientes', icon: 'briefcase', any: ['clientes.read'], searchable: true },
    { label: 'Destinatários', to: '/admin/cadastros/destinatarios', icon: 'mail', any: ['clientes.read-recipients'] },
    { label: 'Entregadores', to: '/admin/cadastros/entregadores', icon: 'account', any: ['frota.read'], searchable: true },
    { label: 'Veículos', to: '/admin/cadastros/veiculos', icon: 'swap', any: ['frota.read-vehicles'], searchable: true },
    { label: 'Disponibilidade', to: '/admin/cadastros/disponibilidade', icon: 'clock', any: ['frota.read-availability'] },
    { label: 'Áreas', to: '/admin/cadastros/areas', icon: 'globe', any: ['servicos.read-areas'], searchable: true },
    { label: 'Serviços', to: '/admin/cadastros/servicos', icon: 'file', any: ['servicos.read'], searchable: true },
  ],
});
adminNav
  .find((g) => g.id === 'administracao')
  ?.items.push({
    label: 'Configurações',
    to: '/admin/configuracoes',
    icon: 'panel',
    any: ['configuracoes.read', 'configuracoes.read-calendar', 'configuracoes.read-reasons', 'indicadores.read-policy'],
    match: '/admin/configuracoes',
  });
clientNav.splice(1, 0, {
  id: 'cadastros',
  label: 'Cadastros',
  items: [
    { label: 'Destinatários', to: '/cliente/destinatarios', icon: 'mail', any: ['clientes.read-book'], searchable: true },
    { label: 'Cobertura', to: '/cliente/cobertura', icon: 'globe', any: ['servicos.check-client'] },
  ],
});
// ---- fim PK-03 ----
// ---- PK-05 · Financeiro (M07) ----
adminNav.splice(adminNav.findIndex((g) => g.id === 'cadastros') + 1 || 2, 0, {
  id: 'financeiro',
  label: 'Financeiro',
  items: [
    { label: 'Tarifas', to: '/admin/financeiro/tarifas', icon: 'file', any: ['tarifas.read'], searchable: true },
    { label: 'Simulador', to: '/admin/financeiro/simulador', icon: 'pulse', any: ['tarifas.quote', 'tarifas.adjust'] },
  ],
});
// ---- fim PK-05 ----
// ---- PK-04 · Operação (M09/M10/M11) ----
adminNav.splice(1, 0, {
  id: 'operacao',
  label: 'Operação',
  items: [
    { label: 'Coletas', to: '/admin/operacao/coletas', icon: 'truck', any: ['coletas.read'], searchable: true },
    { label: 'Encomendas', to: '/admin/operacao/encomendas', icon: 'package', any: ['encomendas.read'], searchable: true },
    { label: 'Leitura de volumes', to: '/admin/operacao/leitura', icon: 'scan', any: ['minutas-etiquetas.scan'] },
  ],
});
clientNav.splice(1, 0, {
  id: 'operacao',
  label: 'Operação',
  items: [
    { label: 'Pedidos', to: '/cliente/encomendas', icon: 'package', any: ['encomendas.read-client'], searchable: true },
    { label: 'Coletas', to: '/cliente/coletas', icon: 'truck', any: ['coletas.read-client'], searchable: true },
  ],
});
// ---- fim PK-04 ----
// ---- PK-06 · Importações (M08) ----
adminNav
  .find((g) => g.id === 'operacao')
  ?.items.push({ label: 'Importações', to: '/admin/operacao/importacoes', icon: 'upload', any: ['importacoes.read'], searchable: true });
clientNav
  .find((g) => g.id === 'operacao')
  ?.items.push({ label: 'Importar', to: '/cliente/importacoes', icon: 'upload', any: ['importacoes.read-client'], searchable: true });
// ---- fim PK-06 ----
// ---- PK-08 · Planejamento, roteirização e romaneios (M14/M15) ----
{
  const operacao = adminNav.find((g) => g.id === 'operacao');
  operacao?.items.push(
    { label: 'Rotas', to: '/admin/operacao/rotas', icon: 'branch', any: ['roteirizacao.read'] },
    { label: 'Romaneios', to: '/admin/operacao/romaneios', icon: 'file', any: ['romaneios.read'] },
  );
}
// ---- fim PK-08 ----
// ---- PK-07 · Custódia, conferência, transferências e expedição (M12/M13) ----
{
  const operacao = adminNav.find((g) => g.id === 'operacao');
  operacao?.items.push(
    { label: 'Custódia', to: '/admin/operacao/custodia', icon: 'warehouse', any: ['custodia.read'], match: '/admin/operacao/custodia', searchable: true },
    { label: 'Expedição', to: '/admin/operacao/expedicao', icon: 'truck', any: ['expedicao.read'] },
    { label: 'Transferências', to: '/admin/operacao/transferencias', icon: 'swap', any: ['expedicao.read-transfer'] },
  );
}
// ---- fim PK-07 ----
// ---- PK-09 · Entregas, ocorrências, comprovantes e reversa (M16–M19) ----
{
  adminNav
    .find((g) => g.id === 'operacao')
    ?.items.push(
      { label: 'Entregas', to: '/admin/operacao/entregas', icon: 'check', any: ['entregas.read'], searchable: true },
      { label: 'Ocorrências', to: '/admin/operacao/ocorrencias', icon: 'alert', any: ['ocorrencias.read'], searchable: true },
      { label: 'Comprovantes', to: '/admin/operacao/comprovantes', icon: 'file', any: ['comprovantes.read'] },
      { label: 'Reversa', to: '/admin/operacao/reversa', icon: 'swap', any: ['reversa.read'] },
    );
  clientNav
    .find((g) => g.id === 'operacao')
    ?.items.push(
      { label: 'Ocorrências', to: '/cliente/ocorrencias', icon: 'alert', any: ['ocorrencias.read-client'] },
      { label: 'Comprovantes', to: '/cliente/comprovantes', icon: 'file', any: ['comprovantes.read-client'] },
      { label: 'Reentregas', to: '/cliente/reversa', icon: 'swap', any: ['reversa.read-client'] },
    );
}
// ---- fim PK-09 ----
// ---- PK-11 · Indicadores (M20) ----
adminNav.splice(adminNav.findIndex((g) => g.id === 'operacao') + 1 || 1, 0, {
  id: 'indicadores',
  label: 'Indicadores',
  items: [
    { label: 'Prazos (SLA)', to: '/admin/indicadores/sla', icon: 'clock', any: ['indicadores.read-sla'], searchable: true },
    { label: 'Relatórios', to: '/admin/indicadores/relatorios', icon: 'pulse', any: ['indicadores.read-report'] },
  ],
});
clientNav
  .find((g) => g.id === 'operacao')
  ?.items.push({ label: 'Relatórios', to: '/cliente/relatorios', icon: 'pulse', any: ['indicadores.read-client-report'] });
// ---- fim PK-11 ----
// ---- PK-10 · Faturamento, recebimentos e comissões (M21/M22) ----
{
  adminNav
    .find((g) => g.id === 'financeiro')
    ?.items.push(
      { label: 'Encargos', to: '/admin/financeiro/encargos', icon: 'file', any: ['faturamento.read-charges'] },
      { label: 'Faturas', to: '/admin/financeiro/faturas', icon: 'briefcase', any: ['faturamento.read'] },
      { label: 'Contas a receber', to: '/admin/financeiro/recebiveis', icon: 'clock', any: ['faturamento.read-receivables'] },
      { label: 'Políticas de comissão', to: '/admin/financeiro/politicas-comissao', icon: 'panel', any: ['comissoes.read-policy'] },
      { label: 'Comissões', to: '/admin/financeiro/comissoes', icon: 'pulse', any: ['comissoes.read'] },
      { label: 'Acertos', to: '/admin/financeiro/acertos', icon: 'check', any: ['comissoes.read-lots'] },
    );
  clientNav.push({
    id: 'financeiro',
    label: 'Financeiro',
    items: [{ label: 'Faturas e extrato', to: '/cliente/financeiro', icon: 'file', any: ['faturamento.read-client'] }],
  });
}
// ---- fim PK-10 ----

export interface HeaderLinks {
  notifications: { to: string; cap: string };
  jobs: { to: string; cap: string };
}

export const headerLinks: Record<Portal, HeaderLinks> = {
  admin: {
    notifications: { to: '/admin/notificacoes', cap: 'notificacoes.read' },
    jobs: { to: '/admin/processamentos', cap: 'notificacoes.read-jobs' },
  },
  client: {
    notifications: { to: '/cliente/notificacoes', cap: 'notificacoes.read-client' },
    jobs: { to: '/cliente/processamentos', cap: 'notificacoes.read-client-jobs' },
  },
};

/** Filtra a navegação pelas permissões efetivas da sessão e remove grupos vazios. */
export function filterNav(groups: NavGroup[], has: (cap: string) => boolean): NavGroup[] {
  return groups
    .map((g) => ({
      ...g,
      items: g.items
        .filter((i) => i.any.length === 0 || i.any.some(has))
        .map((i) => (i.fallback && !has(i.fallback.cap) ? { ...i, to: i.fallback.to } : i)),
    }))
    .filter((g) => g.items.length > 0);
}

export function isActive(item: NavItem, pathname: string): boolean {
  const prefix = item.match ?? item.to;
  if (prefix === '/admin' || prefix === '/cliente') return pathname === prefix || pathname === `${prefix}/`;
  return pathname === prefix || pathname.startsWith(`${prefix}/`);
}
