#!/bin/sh
# Runs before the payload is unpacked (deb: preinst, rpm: %pre).
# Creates the unprivileged service account.

if ! getent group "$PKG_GROUP" >/dev/null 2>&1; then
    groupadd --system "$PKG_GROUP"
fi

if getent passwd "$PKG_USER" >/dev/null 2>&1; then
    :
else
    # The nologin path differs between distros (and minimal images may lack it).
    login_shell=/usr/sbin/nologin
    [ -x "$login_shell" ] || login_shell=/sbin/nologin
    [ -x "$login_shell" ] || login_shell=/bin/false

    useradd --system \
        --gid "$PKG_GROUP" \
        --home-dir "$INSTALL_DIR" \
        --no-create-home \
        --shell "$login_shell" \
        --comment "$PKG_NAME" \
        "$PKG_USER"
fi

exit 0
