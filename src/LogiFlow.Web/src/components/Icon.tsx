import type { SVGProps } from 'react';

/** Conjunto único de ícones outline (traço 1,5 px), 16 ou 20 px. Decorativos por padrão. */
const paths = {
  home: 'M3 9.5 10 4l7 5.5V16a1 1 0 0 1-1 1h-3.5v-4.5h-5V17H4a1 1 0 0 1-1-1V9.5Z',
  users: 'M7.5 9a3 3 0 1 0 0-6 3 3 0 0 0 0 6Zm-5 8c0-2.8 2.2-5 5-5s5 2.2 5 5M13 3.3a3 3 0 0 1 0 5.4M15 12.3c1.5.8 2.5 2.4 2.5 4.2',
  shield: 'M10 2.5 4 5v4.5c0 3.8 2.6 6.9 6 8 3.4-1.1 6-4.2 6-8V5l-6-2.5Z',
  building: 'M4 17V4a1 1 0 0 1 1-1h6a1 1 0 0 1 1 1v13M12 8h3a1 1 0 0 1 1 1v8M2.5 17h15M7 6.5h2M7 9.5h2M7 12.5h2',
  branch: 'M10 17.5s5.5-4.6 5.5-9a5.5 5.5 0 1 0-11 0c0 4.4 5.5 9 5.5 9Zm0-7a2 2 0 1 0 0-4 2 2 0 0 0 0 4Z',
  warehouse: 'M2.5 7.5 10 3l7.5 4.5V17h-15V7.5ZM6 17v-6h8v6M6 13.5h8',
  bell: 'M5 8a5 5 0 0 1 10 0c0 4 1.5 5.5 1.5 5.5h-13S5 12 5 8ZM8.3 16a1.8 1.8 0 0 0 3.4 0',
  jobs: 'M3 5h14M3 10h9M3 15h6M14.5 12v5M12 14.5h5',
  account: 'M10 10a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7Zm-6.5 7.5c.8-3 3.4-5 6.5-5s5.7 2 6.5 5',
  swap: 'M4 7h11l-3-3M16 13H5l3 3',
  logout: 'M8 17H4a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h4M13 14l4-4-4-4M17 10H8',
  menu: 'M3 5h14M3 10h14M3 15h14',
  close: 'M5 5l10 10M15 5 5 15',
  chevron: 'm5 7.5 5 5 5-5',
  sortAsc: 'M10 15V5M6 9l4-4 4 4',
  sortDesc: 'M10 5v10M6 11l4 4 4-4',
  sortNone: 'M7 8l3-3 3 3M7 12l3 3 3-3',
  search: 'M9 15a6 6 0 1 0 0-12 6 6 0 0 0 0 12Zm8 2-3.8-3.8',
  info: 'M10 17.5a7.5 7.5 0 1 0 0-15 7.5 7.5 0 0 0 0 15ZM10 9v5M10 6.5v.5',
  alert: 'M10 3 2 17h16L10 3ZM10 8v4M10 14.5v.5',
  check: 'M4 10.5 8 14.5l8-9',
  download: 'M10 3v10M6 9l4 4 4-4M3.5 16.5h13',
  upload: 'M10 14V4M6 8l4-4 4 4M3.5 16.5h13',
  file: 'M5 2.5h6.5L15 6v11.5H5v-15ZM11 2.5V6.5h4',
  key: 'M7 13a4 4 0 1 1 3.2-1.6L17 18.2M14 15.2l1.6-1.6M12 13.3l1.5-1.5',
  plus: 'M10 4v12M4 10h12',
  external: 'M11 3h6v6M17 3l-8 8M14 12v4.5a.5.5 0 0 1-.5.5h-10a.5.5 0 0 1-.5-.5v-10A.5.5 0 0 1 3.5 6H8',
  chevronRight: 'm7.5 5 5 5-5 5',
  chevronLeft: 'm12.5 5-5 5 5 5',
  chevronUpDown: 'm6.5 8 3.5-3.5L13.5 8M6.5 12l3.5 3.5 3.5-3.5',
  filter: 'M3 5h14M5.5 10h9M8 15h4',
  more: 'M5 10h.01M10 10h.01M15 10h.01',
  panel: 'M3.5 3.5h13a1 1 0 0 1 1 1v11a1 1 0 0 1-1 1h-13a1 1 0 0 1-1-1v-11a1 1 0 0 1 1-1ZM7.5 3.5v13M12.5 8 10.5 10l2 2',
  panelOpen: 'M3.5 3.5h13a1 1 0 0 1 1 1v11a1 1 0 0 1-1 1h-13a1 1 0 0 1-1-1v-11a1 1 0 0 1 1-1ZM7.5 3.5v13M10.5 8l2 2-2 2',
  inbox: 'M2.5 11 5 4h10l2.5 7v4.5a1 1 0 0 1-1 1h-13a1 1 0 0 1-1-1V11Zm0 0h4.5l1 2h4l1-2h4.5',
  arrowRight: 'M4 10h12M11 5l5 5-5 5',
  mail: 'M3 5h14v10H3V5Zm0 0 7 6 7-6',
  clock: 'M10 17.5a7.5 7.5 0 1 0 0-15 7.5 7.5 0 0 0 0 15ZM10 6v4l2.5 2.5',
  briefcase: 'M3 7h14v9.5a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V7Zm4.5 0V4.5a1 1 0 0 1 1-1h3a1 1 0 0 1 1 1V7M3 11.5h14',
  globe: 'M10 17.5a7.5 7.5 0 1 0 0-15 7.5 7.5 0 0 0 0 15ZM2.5 10h15M10 2.5c2 2 3 4.5 3 7.5s-1 5.5-3 7.5c-2-2-3-4.5-3-7.5s1-5.5 3-7.5Z',
  idCard: 'M2.5 4.5h15v11h-15v-11ZM7 10a1.8 1.8 0 1 0 0-3.6A1.8 1.8 0 0 0 7 10Zm-2.5 3.5c.4-1.4 1.4-2.2 2.5-2.2s2.1.8 2.5 2.2M12 8h3.5M12 11h3.5',
  calendar: 'M3.5 5h13v11.5h-13V5ZM3.5 8.5h13M7 3v3.5M13 3v3.5',
  pulse: 'M2.5 10h3l2-5 4 10 2-5h4',
  wifiOff: 'M10 17.5a7.5 7.5 0 1 0 0-15 7.5 7.5 0 0 0 0 15ZM10 6.5v4.5M10 13.5v.5',
  // PK-04 · operação (coletas, encomendas e leitura de códigos)
  package: 'M3 6.5 10 3l7 3.5v7L10 17l-7-3.5v-7ZM3 6.5l7 3.5 7-3.5M10 10v7M6.5 4.8l7 3.5',
  truck: 'M2.5 5h9v8.5h-9V5ZM11.5 8h3l3 3v2.5h-6M5.5 16a1.5 1.5 0 1 0 0-3 1.5 1.5 0 0 0 0 3ZM14.5 16a1.5 1.5 0 1 0 0-3 1.5 1.5 0 0 0 0 3Z',
  scan: 'M3 6.5V4a1 1 0 0 1 1-1h2.5M13.5 3H16a1 1 0 0 1 1 1v2.5M17 13.5V16a1 1 0 0 1-1 1h-2.5M6.5 17H4a1 1 0 0 1-1-1v-2.5M6 7v6M8.5 7v6M11 7v6M14 7v6',
  printer: 'M5.5 7.5V3h9v4.5M5.5 14.5h-2a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1h13a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-2M5.5 11.5h9V17h-9v-5.5Z',
} as const;

export type IconName = keyof typeof paths;

export function Icon({ name, size = 16, title, ...rest }: { name: IconName; size?: 12 | 14 | 16 | 20; title?: string } & SVGProps<SVGSVGElement>) {
  return (
    <svg
      width={size}
      height={size}
      viewBox="0 0 20 20"
      fill="none"
      stroke="currentColor"
      strokeWidth={1.5}
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden={title ? undefined : true}
      role={title ? 'img' : undefined}
      focusable="false"
      {...rest}
    >
      {title ? <title>{title}</title> : null}
      <path d={paths[name]} />
    </svg>
  );
}

/** Marca: símbolo de rota em duas coordenadas, reservado ao LogiFlow. */
export function BrandMark({ size = 24 }: { size?: number }) {
  // Cores por variável: superfícies escuras invertem a marca só por CSS (--lf-mark-bg/--lf-mark-fg).
  const bg = 'var(--lf-mark-bg, var(--lf-primary))';
  const fg = 'var(--lf-mark-fg, #fff)';
  return (
    <svg width={size} height={size} viewBox="0 0 32 32" aria-hidden="true" focusable="false">
      <rect width="32" height="32" rx="6" fill={bg} />
      <circle cx="9" cy="22" r="3" fill="none" stroke={fg} strokeWidth="2" />
      <circle cx="23" cy="10" r="3" fill="none" stroke={fg} strokeWidth="2" />
      <path d="M12 22h5a4 4 0 0 0 4-4v-5" fill="none" stroke={fg} strokeWidth="2" strokeLinecap="round" />
    </svg>
  );
}
