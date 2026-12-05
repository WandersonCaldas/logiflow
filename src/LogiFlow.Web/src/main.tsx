import { StrictMode } from 'react';
import { createRoot, hydrateRoot } from 'react-dom/client';
import '@fontsource/inter/400.css';
import '@fontsource/inter/500.css';
import '@fontsource/inter/600.css';
import '@fontsource/inter/700.css';
import '@fontsource/instrument-serif/400.css';
import '@fontsource/instrument-serif/400-italic.css';
import '@fontsource/ibm-plex-mono/400.css';
import '@fontsource/ibm-plex-mono/500.css';
import './styles/tokens.css';
import './styles/app.css';
import './styles/site.css';
import { App } from './App';

const root = document.getElementById('root');
if (!root) throw new Error('Elemento #root ausente.');

const app = (
  <StrictMode>
    <App />
  </StrictMode>
);

// Páginas do site chegam prerenderizadas (scripts/prerender.mjs) e são hidratadas; os portais partem do shell vazio.
if (root.firstElementChild) hydrateRoot(root, app);
else createRoot(root).render(app);
