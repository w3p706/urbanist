# Build stage (context is repo root ".")
FROM node:22-alpine AS build
WORKDIR /repo/frontend

RUN apk add --no-cache git

COPY frontend/package.json frontend/package-lock.json* ./
RUN npm install

COPY . /repo/

ARG APP_VERSION=""
ARG APP_COMMIT_SHA=""
ENV APP_VERSION=${APP_VERSION}
ENV APP_COMMIT_SHA=${APP_COMMIT_SHA}

RUN npm run build

# Runtime stage
FROM nginx:1.27-alpine
COPY frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /repo/frontend/dist /usr/share/nginx/html

EXPOSE 80
CMD ["nginx", "-g", "daemon off;"]
