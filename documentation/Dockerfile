# syntax=docker/dockerfile:1.10

FROM squidfunk/mkdocs-material:9.7.4 AS build-documentation

RUN pip install "mkdocs-material[imaging]"

ADD . .

RUN mkdocs build

# ---------------------------------------------------------

FROM nginx:1.29.3-alpine3.22

COPY --from=build-documentation /docs/site /usr/share/nginx/html
