# Etapa 1: Compilación del bundle de producción de Angular
FROM node:24-alpine AS build
WORKDIR /app

COPY package*.json ./
RUN npm ci

COPY . .
RUN npm run build

# Etapa 2: Servidor Nginx de Producción para Angular SPA
FROM nginx:alpine

# Configuración personalizada de Nginx con soporte de SPA routing y compresión
COPY nginx.conf /etc/nginx/conf.d/default.conf

# Copiar el bundle de producción compilado de Angular
COPY --from=build /app/dist/client-app/browser /usr/share/nginx/html

EXPOSE 80

CMD ["nginx", "-g", "daemon off;"]
