#!/bin/sh
set -eu

# One-shot, idempotent Garage bootstrap: assign the layout, create an access key that may
# create buckets, and write its credentials for the s3-server. Buckets are created later
# through the s3-server API, which gives the key owner rights on each one.

GARAGE_BIN="/garage"
KEY_NAME="${CALCPAD_KEY_NAME:-calcpad-s3-server}"
ZONE="${CALCPAD_ZONE:-dc1}"
CAPACITY="${CALCPAD_CAPACITY:-10G}"
CREDS_FILE="${CALCPAD_CREDS_FILE:-/shared/garage-creds.env}"
# The non-root user of the s3-server image.
CREDS_UID="${CALCPAD_CREDS_UID:-1654}"

fail() {
    echo "[garage-init] ERROR: $*" >&2
    exit 1
}

echo "[garage-init] waiting for garage RPC..."
tries=0
until "$GARAGE_BIN" status >/dev/null 2>&1; do
    tries=$((tries + 1))
    if [ "$tries" -ge 60 ]; then
        "$GARAGE_BIN" status || true
        fail "garage is not reachable"
    fi
    sleep 1
done

NODE_ID="$("$GARAGE_BIN" node id -q)"
NODE_ID="${NODE_ID%%@*}"
[ -n "$NODE_ID" ] || fail "could not read the node id"

LAYOUT="$("$GARAGE_BIN" layout show)"
VERSION="$(echo "$LAYOUT" | awk -F': *' '/Current cluster layout version/ {print $2}')"
case "$VERSION" in
    0)
        echo "[garage-init] assigning layout for node $NODE_ID"
        "$GARAGE_BIN" layout assign -z "$ZONE" -c "$CAPACITY" "$NODE_ID"
        "$GARAGE_BIN" layout apply --version 1
        ;;
    ''|*[!0-9]*) fail "could not read the layout version" ;;
    *) echo "[garage-init] layout version $VERSION already applied" ;;
esac

if ! "$GARAGE_BIN" key info "$KEY_NAME" >/dev/null 2>&1; then
    echo "[garage-init] creating key $KEY_NAME"
    "$GARAGE_BIN" key create "$KEY_NAME" >/dev/null
fi
"$GARAGE_BIN" key allow --create-bucket "$KEY_NAME" >/dev/null

INFO="$("$GARAGE_BIN" key info --show-secret "$KEY_NAME")"
ACCESS="$(echo "$INFO" | awk '/Key ID:/ {print $3}')"
SECRET="$(echo "$INFO" | awk '/Secret key:/ {print $3}')"
[ -n "$ACCESS" ] && [ -n "$SECRET" ] || fail "could not read the access key"

umask 077
cat >"$CREDS_FILE.tmp" <<EOF
S3__ServiceURL=http://garage:3900
S3__Region=garage
S3__AccessKey=$ACCESS
S3__SecretKey=$SECRET
S3__ForcePathStyle=true
EOF
chown "$CREDS_UID" "$CREDS_FILE.tmp"
chmod 400 "$CREDS_FILE.tmp"
mv -f "$CREDS_FILE.tmp" "$CREDS_FILE"

echo "[garage-init] wrote credentials to $CREDS_FILE"
