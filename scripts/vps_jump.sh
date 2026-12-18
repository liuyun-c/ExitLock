#!/bin/sh
# ExitLock self-hosted jump (一键自建跳板): run as root on the user's own overseas VPS. ExitLock
# sends this over SSH and runs it; it can also be run by hand:
#   sh vps_jump.sh [--sni www.microsoft.com] [--port 443]     install, or print the existing jump
#   sh vps_jump.sh --remove                                    take it off again
# It installs the same pinned mihomo ExitLock uses as its own core (checked against its SHA-256)
# as a VLESS + REALITY (Vision) server under systemd, as its own system user that can bind the
# port and nothing else, and refuses connections back into the VPS itself or private networks.
# The key, UUID and short id are made on the VPS and kept in /etc/exitlock-jump, so running it
# again gives the same link. The last line is what ExitLock reads:
#   EXITLOCK-JUMP port=443 uuid=... pbk=... sid=... sni=...
# Failures end with "EXITLOCK-FAIL <reason>" and exit code 1.
set -u

VERSION=v1.19.34
SHA_AMD64=2763f5b414527f7baf6dc57e3f82f3ab561eedf34bfd7c2f2cde1f7e592efe06
SHA_ARM64=daaf78a6240a282cdfd75bcbf98fe321f6bd52765cc29e79f344191198f0b50f
BASE=https://github.com/MetaCubeX/mihomo/releases/download/$VERSION

DIR=/etc/exitlock-jump
BIN=/usr/local/lib/exitlock-jump/mihomo
UNIT=/etc/systemd/system/exitlock-jump.service
SNI=www.microsoft.com
PORT=
REMOVE=0

fail() { echo "EXITLOCK-FAIL $*"; exit 1; }
say() { echo "EXITLOCK-STEP $*"; }

while [ $# -gt 0 ]; do
    case "$1" in
        --sni) SNI="${2:-}"; shift 2 ;;
        --port) PORT="${2:-}"; shift 2 ;;
        --remove) REMOVE=1; shift ;;
        *) fail "unknown argument $1" ;;
    esac
done

[ "$(id -u)" = 0 ] || fail "not-root"
command -v systemctl >/dev/null 2>&1 && [ -d /run/systemd/system ] || fail "no-systemd"
case "$SNI" in
    *[!A-Za-z0-9.-]*|'') fail "bad-sni" ;;
esac
case "$PORT" in
    ''|*[!0-9]*) [ -z "$PORT" ] || fail "bad-port" ;;
esac

if [ "$REMOVE" = 1 ]; then
    systemctl disable --now exitlock-jump >/dev/null 2>&1
    rm -f "$UNIT"; systemctl daemon-reload
    rm -rf "$DIR" /usr/local/lib/exitlock-jump /var/lib/exitlock-jump
    userdel exitlock-jump >/dev/null 2>&1
    echo "EXITLOCK-REMOVED"
    exit 0
fi

case "$(uname -m)" in
    x86_64|amd64) FILE=mihomo-linux-amd64-compatible-$VERSION.gz; SHA=$SHA_AMD64 ;;
    aarch64|arm64) FILE=mihomo-linux-arm64-$VERSION.gz; SHA=$SHA_ARM64 ;;
    *) fail "arch $(uname -m)" ;;
esac

fetch() {
    if command -v curl >/dev/null 2>&1; then curl -fsSL --retry 3 -o "$2" "$1"
    elif command -v wget >/dev/null 2>&1; then wget -q -O "$2" "$1"
    else return 9; fi
}

have_core() { [ -x "$BIN" ] && "$BIN" -v 2>/dev/null | grep -q "Mihomo Meta $VERSION "; }

if ! have_core; then
    say download
    tmp=$(mktemp -d) || fail "mktemp"
    fetch "$BASE/$FILE" "$tmp/core.gz" || { rm -rf "$tmp"; fail "download"; }
    got=$(sha256sum "$tmp/core.gz" | cut -d' ' -f1)
    [ "$got" = "$SHA" ] || { rm -rf "$tmp"; fail "sha256 $got"; }
    mkdir -p "$(dirname "$BIN")"
    gunzip -c "$tmp/core.gz" > "$BIN.new" && chmod 755 "$BIN.new" && mv -f "$BIN.new" "$BIN" || { rm -rf "$tmp"; fail "unpack"; }
    rm -rf "$tmp"
    have_core || fail "core-run"
fi

mkdir -p "$DIR" && chmod 700 "$DIR"
STATE=$DIR/state
if [ -f "$STATE" ]; then
    . "$STATE"
else
    say keys
    UUID=$("$BIN" generate uuid 2>/dev/null | head -n1)
    PAIR=$("$BIN" generate reality-keypair 2>/dev/null)
    PRIV=$(echo "$PAIR" | sed -n 's/^PrivateKey: *//p')
    PBK=$(echo "$PAIR" | sed -n 's/^PublicKey: *//p')
    SID=$(od -An -N4 -tx1 /dev/urandom | tr -d ' \n')
    [ -n "$UUID" ] && [ -n "$PRIV" ] && [ -n "$PBK" ] && [ -n "$SID" ] || fail "keys"
    OLDPORT=
fi

# A TCP port something listens on (state 0A in /proc/net/tcp and tcp6: no ss or netstat needed).
listening() {
    set -- "$(printf '%04X' "$1")"
    for t in /proc/net/tcp /proc/net/tcp6; do
        [ -r "$t" ] && awk -v p="$1" 'NR > 1 && $4 == "0A" { split($2, a, ":"); if (a[2] == p) f = 1 } END { exit !f }' "$t" && return 0
    done
    return 1
}
if [ -z "$PORT" ]; then
    if [ -n "${OLDPORT:-}" ]; then PORT=$OLDPORT
    else
        for p in 443 8443 2053 2083 2096; do
            if ! listening "$p"; then PORT=$p; break; fi
        done
        [ -n "$PORT" ] || fail "no-free-port"
    fi
elif [ "$PORT" != "${OLDPORT:-}" ] && listening "$PORT"; then
    fail "port-busy $PORT"
fi
[ -z "${OLDSNI:-}" ] || [ "$SNI" != www.microsoft.com ] || SNI=$OLDSNI

umask 077
cat > "$STATE" <<EOF
UUID=$UUID
PRIV=$PRIV
PBK=$PBK
SID=$SID
OLDPORT=$PORT
OLDSNI=$SNI
EOF

cat > "$DIR/config.yaml" <<EOF
log-level: warning
mode: rule
ipv6: true
allow-lan: false
listeners:
  - name: exitlock-in
    type: vless
    port: $PORT
    listen: 0.0.0.0
    users:
      - username: exitlock
        uuid: $UUID
        flow: xtls-rprx-vision
    reality-config:
      dest: $SNI:443
      private-key: $PRIV
      short-id: ["$SID"]
      server-names: ["$SNI"]
rules:
  - IP-CIDR,127.0.0.0/8,REJECT,no-resolve
  - IP-CIDR,10.0.0.0/8,REJECT,no-resolve
  - IP-CIDR,172.16.0.0/12,REJECT,no-resolve
  - IP-CIDR,192.168.0.0/16,REJECT,no-resolve
  - IP-CIDR,169.254.0.0/16,REJECT,no-resolve
  - IP-CIDR,100.64.0.0/10,REJECT,no-resolve
  - IP-CIDR6,::1/128,REJECT,no-resolve
  - IP-CIDR6,fc00::/7,REJECT,no-resolve
  - IP-CIDR6,fe80::/10,REJECT,no-resolve
  - DST-PORT,25,REJECT
  - MATCH,DIRECT
EOF
id exitlock-jump >/dev/null 2>&1 || useradd --system --no-create-home --home-dir /nonexistent --shell /usr/sbin/nologin exitlock-jump 2>/dev/null \
    || adduser -S -H -h /nonexistent -s /sbin/nologin exitlock-jump 2>/dev/null || fail "user"
chgrp exitlock-jump "$DIR/config.yaml" && chmod 640 "$DIR/config.yaml"
chgrp exitlock-jump "$DIR" && chmod 750 "$DIR"
"$BIN" -d "$DIR" -f "$DIR/config.yaml" -t >/dev/null 2>&1 || fail "config"

cat > "$UNIT" <<EOF
[Unit]
Description=ExitLock jump (mihomo $VERSION, VLESS REALITY)
After=network-online.target
Wants=network-online.target

[Service]
User=exitlock-jump
Group=exitlock-jump
StateDirectory=exitlock-jump
ExecStart=$BIN -d /var/lib/exitlock-jump -f $DIR/config.yaml
AmbientCapabilities=CAP_NET_BIND_SERVICE
CapabilityBoundingSet=CAP_NET_BIND_SERVICE
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
Restart=always
RestartSec=3
LimitNOFILE=65535

[Install]
WantedBy=multi-user.target
EOF
say start
systemctl daemon-reload
systemctl enable exitlock-jump >/dev/null 2>&1
systemctl restart exitlock-jump || fail "start"

if command -v ufw >/dev/null 2>&1 && ufw status 2>/dev/null | grep -q "Status: active"; then
    ufw allow "$PORT"/tcp >/dev/null 2>&1
fi
if command -v firewall-cmd >/dev/null 2>&1 && firewall-cmd --state >/dev/null 2>&1; then
    firewall-cmd -q --permanent --add-port="$PORT"/tcp && firewall-cmd -q --reload
fi

i=0
while [ $i -lt 20 ]; do
    if systemctl is-active -q exitlock-jump && listening "$PORT"; then
        echo "EXITLOCK-JUMP port=$PORT uuid=$UUID pbk=$PBK sid=$SID sni=$SNI"
        exit 0
    fi
    i=$((i + 1)); sleep 1
done
fail "not-listening $(systemctl is-active exitlock-jump 2>&1)"
