# Frontend LogiFlow: build no Node, runtime estático sem Node (nginx sem privilégios).
FROM node:24.22.3-alpine AS build
WORKDIR /app
COPY src/LogiFlow.Web/package.json src/LogiFlow.Web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY src/LogiFlow.Web/ ./
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.29-alpine AS runtime
COPY infra/nginx/web.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 8080
