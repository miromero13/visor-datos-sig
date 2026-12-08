FROM mcr.microsoft.com/mssql/server:2022-latest
# Retain the upstream mssql user and invoke its launch/permissions entrypoint
# after loading the private file; do not replace its behavior with a root launch.
COPY --chmod=0555 backend/sqlserver/container-entrypoint.sh /usr/local/bin/sig-sqlserver-entrypoint.sh
ENTRYPOINT ["/bin/sh", "/usr/local/bin/sig-sqlserver-entrypoint.sh", "/opt/mssql/bin/launch_sqlservr.sh"]
CMD ["/opt/mssql/bin/sqlservr"]
