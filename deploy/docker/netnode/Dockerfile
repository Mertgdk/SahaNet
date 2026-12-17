# SahaNet demo ağ düğümü: router / switch / cihaz (ROLE ile seçilir)
FROM alpine:3.22

RUN apk add --no-cache net-snmp iproute2 iproute2-tc iptables socat

COPY ortak.sh /usr/local/lib/sahanet/ortak.sh
COPY entrypoint.sh wanctl portctl svcctl /usr/local/bin/
RUN chmod +x /usr/local/bin/entrypoint.sh /usr/local/bin/wanctl /usr/local/bin/portctl /usr/local/bin/svcctl

ENTRYPOINT ["/usr/local/bin/entrypoint.sh"]
