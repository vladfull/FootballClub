FROM node:22-alpine AS build
WORKDIR /src
COPY staff-web/package*.json ./
RUN npm ci --no-audit --no-fund
COPY staff-web/ .
ARG VITE_AUTHORITY=http://localhost:5000
ARG VITE_API_BASE=http://localhost:5000
ENV VITE_AUTHORITY=$VITE_AUTHORITY VITE_API_BASE=$VITE_API_BASE
RUN npm run build
FROM nginx:alpine
COPY staff-web/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/dist /usr/share/nginx/html
