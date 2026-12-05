# Frontend LogiFlow: build no Node (cliente + prerender do site), runtime estático sem Node (nginx sem privilégios).
FROM node:24.22.3-alpine AS build
# Identificação pública da versão (RNF-18): versão, repositório e referência do código-fonte correspondente.
ARG LOGIFLOW_VERSION
ARG LOGIFLOW_SOURCE_URL
ARG LOGIFLOW_SOURCE_REF
ARG LOGIFLOW_SITE_ORIGIN
ARG LOGIFLOW_CONTACT_EMAIL
ARG LOGIFLOW_PRIVACY_CONTROLLER
ARG LOGIFLOW_PRIVACY_EMAIL
ENV LOGIFLOW_VERSION=$LOGIFLOW_VERSION LOGIFLOW_SOURCE_URL=$LOGIFLOW_SOURCE_URL LOGIFLOW_SOURCE_REF=$LOGIFLOW_SOURCE_REF \
    LOGIFLOW_SITE_ORIGIN=$LOGIFLOW_SITE_ORIGIN LOGIFLOW_CONTACT_EMAIL=$LOGIFLOW_CONTACT_EMAIL \
    LOGIFLOW_PRIVACY_CONTROLLER=$LOGIFLOW_PRIVACY_CONTROLLER LOGIFLOW_PRIVACY_EMAIL=$LOGIFLOW_PRIVACY_EMAIL
WORKDIR /w/src/LogiFlow.Web
COPY src/LogiFlow.Web/package.json src/LogiFlow.Web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY LICENSE /w/LICENSE
COPY src/LogiFlow.Web/ ./
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.29-alpine AS runtime
COPY infra/nginx/web.conf /etc/nginx/conf.d/default.conf
COPY --from=build /w/src/LogiFlow.Web/dist /usr/share/nginx/html
EXPOSE 8080
