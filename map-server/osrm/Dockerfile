# OSRM image for the map server: graph preparation (osrm-prepare) and the
# routing API (osrm). Build context: map-server/ (see docker-compose.yml).
#
# Same OSRM release as the local Homebrew osrm-backend (26.11.0) so graphs and
# behaviour match between local and production. The official image ships the
# car profile at /opt/car.lua (with /opt/lib/*.lua) and no curl.
FROM ghcr.io/project-osrm/osrm-backend:v26.11.0-debian

RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl \
    && rm -rf /var/lib/apt/lists/* \
    && test -f /opt/car.lua

COPY scripts/prepare-osrm.sh /opt/map-server/scripts/prepare-osrm.sh
COPY osrm/run-prepare.sh /opt/map-server/osrm/run-prepare.sh
RUN chmod 0755 /opt/map-server/scripts/prepare-osrm.sh /opt/map-server/osrm/run-prepare.sh

# The whole osrm-data volume is mounted at /data so prepare-osrm.sh can build
# in /data/osrm.new and swap it into /data/osrm (a mount point cannot be renamed).
ENV MAP_DATA_DIR=/data \
    OSRM_PROFILE=/opt/car.lua

WORKDIR /data
EXPOSE 5000
CMD ["osrm-routed", "--algorithm", "mld", "--max-table-size", "1000", "/data/osrm/bolivia-latest.osrm"]
