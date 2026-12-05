/**
 * Ilustrações próprias do site (SVG inline, sem imagem externa). Todas são decorativas (`aria-hidden`): o texto ao
 * lado carrega o significado. Cores por `currentColor` e variáveis do tema.
 */

const stroke = { fill: 'none', stroke: 'currentColor', strokeWidth: 1.5, strokeLinecap: 'round', strokeLinejoin: 'round' } as const;

export type StepIconName = 'solicitar' | 'organizar' | 'expedir' | 'entregar' | 'conciliar';

/** Ícones dos cinco passos do fluxo, desenhados na mesma grade de 32 px. */
export function StepIcon({ name }: { name: StepIconName }) {
  return (
    <svg width="32" height="32" viewBox="0 0 32 32" aria-hidden="true" focusable="false" className="lf-s-step-icon">
      {name === 'solicitar' ? (
        <g {...stroke}>
          <path d="M8 4.5h11l5 5v18H8z" />
          <path d="M19 4.5v5h5" />
          <path d="M16 14v8M12 18h8" />
        </g>
      ) : name === 'organizar' ? (
        <g {...stroke}>
          <path d="M4.5 27.5v-22M27.5 27.5v-22M4.5 15.5h23M4.5 27.5h23" />
          <path d="M8 15.5v-6h7v6M18 15.5v-4h6v4M8 27.5v-5h5v5M16 27.5v-7h8v7" />
        </g>
      ) : name === 'expedir' ? (
        <g {...stroke}>
          <path d="M3.5 8.5h15v14h-15z" />
          <path d="M18.5 12.5h5.5l4.5 5.5v4.5h-10" />
          <circle cx="9" cy="24.5" r="2.5" />
          <circle cx="23" cy="24.5" r="2.5" />
          <path d="M7 13h7M7 17h4" />
        </g>
      ) : name === 'entregar' ? (
        <g {...stroke}>
          <path d="M16 28.5s8.5-7.4 8.5-14.5a8.5 8.5 0 1 0-17 0c0 7.1 8.5 14.5 8.5 14.5z" />
          <path d="m12.5 13.8 2.6 2.6 4.6-5" />
        </g>
      ) : (
        <g {...stroke}>
          <path d="M16 4.5v23M9 27.5h14M5.5 9.5h21" />
          <path d="m5.5 9.5-3 8a3 3 0 0 0 6 0zM26.5 9.5l-3 8a3 3 0 0 0 6 0z" />
          <circle cx="16" cy="4.5" r="1" />
        </g>
      )}
    </svg>
  );
}

/** Malha e rota de fundo da abertura: duas coordenadas ligadas por um trajeto pontilhado (motivo da marca). */
export function HeroBackdrop() {
  return (
    <svg className="lf-s-hero-backdrop" viewBox="0 0 1200 640" preserveAspectRatio="xMidYMid slice" aria-hidden="true" focusable="false">
      <defs>
        <pattern id="lf-s-grid" width="40" height="40" patternUnits="userSpaceOnUse">
          <path d="M40 0H0v40" fill="none" stroke="currentColor" strokeOpacity="0.07" strokeWidth="1" />
        </pattern>
        <linearGradient id="lf-s-fade" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0" stopColor="#fff" stopOpacity="1" />
          <stop offset="1" stopColor="#fff" stopOpacity="0" />
        </linearGradient>
        <mask id="lf-s-mask">
          <rect width="1200" height="640" fill="url(#lf-s-fade)" />
        </mask>
      </defs>
      <g mask="url(#lf-s-mask)">
        <rect width="1200" height="640" fill="url(#lf-s-grid)" />
        <path d="M-20 520c140-10 210-90 330-86s170 70 290 52 160-150 300-176 220 10 320-20" fill="none" stroke="currentColor" strokeOpacity="0.1" />
        <path d="M-20 380c120 20 200 90 330 80s190-110 310-100 200 120 600 60" fill="none" stroke="currentColor" strokeOpacity="0.07" />
        <path d="M-20 240c160 10 240 60 360 54s200-80 330-70 220 70 550 30" fill="none" stroke="currentColor" strokeOpacity="0.05" />
      </g>
    </svg>
  );
}

/** Rota curta entre duas coordenadas, usada como fio condutor das seções. */
export function RouteRule() {
  return (
    <svg className="lf-s-route-rule" viewBox="0 0 160 24" aria-hidden="true" focusable="false">
      <circle cx="8" cy="12" r="4.5" fill="none" stroke="currentColor" strokeWidth="1.5" />
      <path d="M14 12h40a6 6 0 0 0 6-6 6 6 0 0 1 6-6h0" fill="none" stroke="currentColor" strokeWidth="1.5" strokeDasharray="2 5" strokeLinecap="round" transform="translate(0 6)" />
      <path d="M72 12h74" fill="none" stroke="currentColor" strokeWidth="1.5" strokeDasharray="2 5" strokeLinecap="round" />
      <circle cx="152" cy="12" r="4.5" fill="currentColor" />
    </svg>
  );
}

export type SegmentArtName = 'urbana' | 'distribuicao' | 'varejo' | 'ecommerce';

/** Ilustrações dos quatro segmentos (RN-01-01), em traço único sobre placa clara. */
export function SegmentArt({ name }: { name: SegmentArtName }) {
  return (
    <svg className="lf-s-segment-art" viewBox="0 0 200 112" aria-hidden="true" focusable="false">
      <rect x="0.5" y="0.5" width="199" height="111" rx="7.5" className="lf-s-art-plate" />
      {name === 'urbana' ? (
        <g {...stroke}>
          <path d="M14 92V52h18v40M32 92V36h22v56M54 92V60h14v32M128 92V44h20v48M148 92V58h18v34M166 92V30h20v62" className="lf-s-art-soft" />
          <path d="M8 92h184" />
          <path d="M74 76h36l8 9v7H74z" className="lf-s-art-fill" />
          <path d="M74 76V62h30v14" />
          <circle cx="84" cy="93" r="4" className="lf-s-art-fill" />
          <circle cx="108" cy="93" r="4" className="lf-s-art-fill" />
          <path d="M30 22c30 0 40 18 70 18s40-16 64-16" strokeDasharray="2 6" className="lf-s-art-accent" />
          <circle cx="30" cy="22" r="4" className="lf-s-art-accent" />
          <circle cx="164" cy="24" r="4" className="lf-s-art-accent lf-s-art-dot" />
        </g>
      ) : name === 'distribuicao' ? (
        <g {...stroke}>
          <path d="M84 56 100 44l16 12v22H84z" className="lf-s-art-fill" />
          <path d="M94 78V66h12v12" />
          <path d="M22 32l10-7 10 7v13H22zM158 32l10-7 10 7v13h-20zM22 84l10-7 10 7v13H22zM158 84l10-7 10 7v13h-20z" className="lf-s-art-soft" />
          <path d="M44 40c18 4 26 10 38 20M156 40c-18 4-26 10-38 20M44 90c18-2 26-6 38-12M156 90c-18-2-26-6-38-12" strokeDasharray="2 6" className="lf-s-art-accent" />
          <circle cx="100" cy="30" r="3" className="lf-s-art-accent lf-s-art-dot" />
        </g>
      ) : name === 'varejo' ? (
        <g {...stroke}>
          <path d="M40 46h88v46H40z" className="lf-s-art-fill" />
          <path d="M36 30h96l6 16H30z" />
          <path d="M46 30l-4 16M62 30l-2 16M78 30v16M94 30l2 16M110 30l4 16M126 30l6 16" className="lf-s-art-soft" />
          <path d="M56 92V64h20v28M90 60h26v16H90z" />
          <path d="M140 92h40V70h-40zM146 70V58h28v12" className="lf-s-art-soft" />
          <path d="M152 81h16" className="lf-s-art-accent" />
          <path d="M14 92h178" />
        </g>
      ) : (
        <g {...stroke}>
          <rect x="18" y="20" width="96" height="66" rx="5" className="lf-s-art-fill" />
          <path d="M18 32h96" />
          <circle cx="26" cy="26" r="1" />
          <circle cx="32" cy="26" r="1" />
          <path d="M30 46h30M30 56h44M30 66h22" className="lf-s-art-soft" />
          <path d="M84 50h18v18H84zM84 56h18M93 50v6" className="lf-s-art-accent" />
          <path d="M116 60c18 0 24 18 42 18" strokeDasharray="2 6" className="lf-s-art-accent" />
          <path d="M160 74l12-10 12 10v18h-24z" />
          <path d="M168 92v-9h8v9" />
          <path d="M8 92h184" />
        </g>
      )}
    </svg>
  );
}

/** Painel de código aberto: ramificação de commits até uma versão publicada. */
export function SourceArt() {
  return (
    <svg className="lf-s-source-art" viewBox="0 0 320 120" aria-hidden="true" focusable="false">
      <g {...stroke}>
        <path d="M10 84h300" strokeOpacity="0.45" />
        <path d="M70 84c20 0 20-44 44-44h92c24 0 24 44 44 44" strokeOpacity="0.8" />
        {[30, 70, 250, 290].map((x) => (
          <circle key={x} cx={x} cy="84" r="5" fill="var(--lf-s-deep)" />
        ))}
        {[130, 170].map((x) => (
          <circle key={x} cx={x} cy="40" r="5" fill="var(--lf-s-deep)" />
        ))}
        <circle cx="290" cy="84" r="9" strokeOpacity="0.5" />
      </g>
      <text x="306" y="112" textAnchor="end" className="lf-s-source-art-label">
        versão publicada
      </text>
    </svg>
  );
}
