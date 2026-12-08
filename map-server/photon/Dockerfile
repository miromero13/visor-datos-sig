# Photon image for the map server: index import (photon-prepare) and the
# geocoding API (photon). Build context: map-server/ (see docker-compose.yml).
FROM eclipse-temurin:21-jre-noble

ARG PHOTON_VERSION=1.0.0
# SHA-256 published by GitHub for the photon-1.0.0.jar release asset.
ARG PHOTON_SHA256=b2eaad11add95aad149d1e72e67a4df5f6694e725ac5363793a912c5b3e3a7df

RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl zstd \
    && rm -rf /var/lib/apt/lists/*

# Download the jar at build time so containers never fetch it at runtime.
RUN mkdir -p /opt/photon \
    && curl -fL --retry 3 --retry-delay 5 -o "/opt/photon/photon-${PHOTON_VERSION}.jar" \
       "https://github.com/komoot/photon/releases/download/${PHOTON_VERSION}/photon-${PHOTON_VERSION}.jar" \
    && echo "${PHOTON_SHA256}  /opt/photon/photon-${PHOTON_VERSION}.jar" | sha256sum -c -

# Run as an unprivileged user. /data is created owned by that user so an empty
# named volume mounted there inherits the ownership on first use.
RUN useradd --system --uid 10001 --user-group --home-dir /data --shell /usr/sbin/nologin photon \
    && mkdir -p /data \
    && chown photon:photon /data

COPY scripts/prepare-photon.sh /opt/map-server/scripts/prepare-photon.sh
COPY photon/run-prepare.sh /opt/map-server/photon/run-prepare.sh
COPY photon/serve.sh /opt/map-server/photon/serve.sh
RUN chmod 0755 /opt/map-server/scripts/prepare-photon.sh \
        /opt/map-server/photon/run-prepare.sh \
        /opt/map-server/photon/serve.sh

# The whole photon-data volume is mounted at /data so prepare-photon.sh can
# import into /data/photon.new and swap it into /data/photon; the dump download
# (/data/downloads) also lives in the volume.
ENV PHOTON_VERSION=${PHOTON_VERSION} \
    PHOTON_JAR=/opt/photon/photon-${PHOTON_VERSION}.jar \
    MAP_DATA_DIR=/data \
    PHOTON_LANGUAGES=es,en \
    JAVA_OPTS=-Xmx2g

USER photon
WORKDIR /data
EXPOSE 2322
CMD ["/opt/map-server/photon/serve.sh"]
