# syntax=docker/dockerfile:1

FROM node:22-alpine AS build
WORKDIR /app

COPY package.json package-lock.json ./
RUN npm ci

COPY . .
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.29-alpine AS final

# nginx-unprivileged runs as uid/gid 101. Copy ownership explicitly; the source config may have
# restrictive local modes, so the target mode is also explicit.
COPY --from=build --chown=101:101 /app/dist /usr/share/nginx/html
COPY --chown=101:101 --chmod=0644 nginx.conf /etc/nginx/conf.d/default.conf

EXPOSE 8080
