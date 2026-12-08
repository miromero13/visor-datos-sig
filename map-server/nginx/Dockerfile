# Nginx front for the map server (the only service exposed; Coolify's proxy
# terminates HTTPS in front of it). Build context: map-server/.
#
# The repository layout (nginx/, scripts/, styles/) is mirrored under
# /opt/map-server so scripts/render-config.sh finds the template and the style
# templates exactly as it does locally.
FROM nginx:1.30-alpine

COPY nginx/map-server.conf.template /opt/map-server/nginx/map-server.conf.template
COPY scripts/render-config.sh /opt/map-server/scripts/render-config.sh
COPY styles/ /opt/map-server/styles/
COPY demo/ /srv/map/demo/
COPY nginx/docker-entrypoint.sh /usr/local/bin/map-server-entrypoint.sh

RUN chmod 0755 /opt/map-server/scripts/render-config.sh /usr/local/bin/map-server-entrypoint.sh \
    && rm -f /etc/nginx/conf.d/default.conf \
    && mkdir -p /srv/map/tiles

# MAP_BASE_URL has no default on purpose: the entrypoint refuses to start
# without it (docker-compose.yml also requires it).
ENV LISTEN_PORT=80 \
    CORS_ORIGINS=* \
    TILES_DIR=/srv/map/tiles \
    DEMO_DIR=/srv/map/demo \
    OSRM_UPSTREAM=osrm:5000 \
    PHOTON_UPSTREAM=photon:2322 \
    RESOLVER=127.0.0.11

EXPOSE 80
# Replacing ENTRYPOINT resets the base image CMD, so it is set again here.
ENTRYPOINT ["/usr/local/bin/map-server-entrypoint.sh"]
CMD ["nginx", "-g", "daemon off;"]
