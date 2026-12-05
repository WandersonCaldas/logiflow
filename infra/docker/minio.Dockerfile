# MinIO comunitário compilado do código-fonte em revisão fixada (decisão D06: baseline de desenvolvimento).
# Origem verificável: tag e commit conferidos antes do build.
FROM golang:1.24-alpine AS build
ARG MINIO_TAG=RELEASE.2025-09-07T16-13-09Z
ARG MINIO_COMMIT=07c3a429bfed433e49018cb0f78a52145d4bedeb
ARG MC_TAG=RELEASE.2025-08-13T08-35-41Z
ARG MC_COMMIT=7394ce0dd2a80935aded936b09fa12cbb3cb8096
RUN apk add --no-cache git ca-certificates
WORKDIR /src
RUN git clone --depth 1 --branch "$MINIO_TAG" https://github.com/minio/minio.git minio \
 && test "$(git -C minio rev-parse HEAD)" = "$MINIO_COMMIT" \
 && git clone --depth 1 --branch "$MC_TAG" https://github.com/minio/mc.git mc \
 && test "$(git -C mc rev-parse HEAD)" = "$MC_COMMIT"
ENV CGO_ENABLED=0
RUN cd minio && go build -trimpath -ldflags "-s -w" -o /out/minio . \
 && cd ../mc && go build -trimpath -ldflags "-s -w" -o /out/mc .

FROM alpine:3.22 AS minio
RUN apk add --no-cache ca-certificates curl && adduser -D -u 10001 minio && mkdir /data && chown minio /data
COPY --from=build /out/minio /usr/local/bin/minio
USER minio
EXPOSE 9000
ENTRYPOINT ["/usr/local/bin/minio"]

FROM alpine:3.22 AS mc
RUN apk add --no-cache ca-certificates && adduser -D -u 10001 mc
COPY --from=build /out/mc /usr/local/bin/mc
USER mc
ENTRYPOINT ["/usr/local/bin/mc"]
