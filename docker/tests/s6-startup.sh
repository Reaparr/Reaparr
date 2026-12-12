#!/usr/bin/env bash
# Run from the repository root. Tests the production /init stage, not the Reaparr application.
set -euo pipefail

# Supply an identity probe in place of .NET. The real longrun must exec it after
# the permission check, with the original argument, environment and runtime IDs.
base="s6-permissions-base:probe-$$"
image="s6-permissions-test:probe-$$"
cleanup() {
    docker image rm -f "$image" "$base" >/dev/null 2>&1 || true
}
trap cleanup EXIT
docker buildx build --load --target s6-base -t "$base" -f docker/Dockerfile .
docker buildx build --load -t "$image" --build-arg BASE="$base" - <<'DOCKERFILE'
ARG BASE=scratch
FROM ${BASE}
COPY --chmod=0755 <<'PROBE' /usr/local/bin/dotnet
#!/bin/bash
set -eu
printf 'longrun invoked: %s\n' "$1"
[[ $1 == /app/Reaparr.AppHost.dll ]]
config=${REAPARR_CONFIG_PATH:-/Config}
[[ $EUID != 0 && -w $config && $(umask) == 0002 ]]
printf 'service=%s:%s config=%s\n' "$(id -u)" "$(id -g)" "$config"
exec sleep 20
PROBE
COPY --chmod=0755 <<'INIT' /custom-cont-init.d/prepare
#!/bin/bash
if [[ ${DENY_AFTER_INIT:-} == 1 ]]; then
    touch /Config/ReaparrDB.db
    chmod 0400 /Config/ReaparrDB.db
fi
# Simulate a later init hook undoing a valid mapping. The oneshot must reject the
# resulting identity even though the configured PUID is not zero.
if [[ ${REMAP_AFTER_INIT:-} == 1 ]]; then
    usermod -o -u 0 abc
fi
if [[ ${BROKEN_SYMLINK:-} == 1 ]]; then
    ln -s /nonexistent /Config/ReaparrDB.db
fi
INIT
RUN printf /custom > /config-path
CMD ["/bin/bash", "-ec", "s6-rc-db check; s6-rc-db all-dependencies reaparr; s6-rc -a list; sleep 1"]
DOCKERFILE

# Every case gets a separate ephemeral filesystem, no host mounts, ports or network.
run_case() {
    local expected=$1 status=0 output
    shift
    output=$(timeout --kill-after=5s 25s docker run --rm --network none --restart=no -e S6_VERBOSITY=2 "$@" "$image" 2>&1) || status=$?
    if [[ $expected == denied || $expected == root || $expected == broken_symlink ]]; then
        [[ $status -gt 0 && $status -lt 100 ]] || { printf '%s\n' "$output" >&2; return 1; }
        if [[ $expected == root ]]; then
            [[ $output == *'will not run as UID 0'* ]] || { printf '%s\n' "$output" >&2; return 1; }
        elif [[ $expected == broken_symlink ]]; then
            [[ $output == *'Reaparr requires read/write access'* && $output == *'Broken symlink owned by UID:GID'* ]] || { printf '%s\n' "$output" >&2; return 1; }
        else
            [[ $output == *'Reaparr requires read/write access'* ]] || { printf '%s\n' "$output" >&2; return 1; }
        fi
        [[ $output == *'stopping the container'* && $output != *'longrun invoked:'* ]]
    else
        [[ $status == 0 && $output == *"service=$expected"* ]] || { printf '%s\n' "$output" >&2; return 1; }
        [[ $output == *'service init-reaparr-config successfully started'*'service reaparr: starting'* ]]
        [[ $output != *'service svc-cron: starting'* ]]
    fi
    printf 'PASS %s (exit %s)\n' "$expected" "$status"
}

run_case '911:911 config=/Config' --tmpfs /Config:mode=0755
run_case '1000:1000 config=/Config' --tmpfs /Config:mode=0755 -e PUID=1000 -e PGID=1000
run_case '99:100 config=/Config' --tmpfs /Config:mode=0755 -e PUID=99 -e PGID=100
run_case '1001:1002 config=/custom' --tmpfs /custom:uid=1001,gid=1002,mode=0700 -e FILE__REAPARR_CONFIG_PATH=/config-path -e PUID=1001 -e PGID=1002
run_case '1234:2345 config=/Config' --user 1234:2345 --tmpfs /Config:uid=1234,gid=2345,mode=0700
run_case '911:1001 config=/Config' --tmpfs /Config:mode=0755 -e PUID=911 -e PGID=1001
run_case '911:1001 config=/Config' --read-only -e S6_READ_ONLY_ROOT=1 --tmpfs /run:exec --tmpfs /tmp --tmpfs /Config:uid=911,gid=1001,mode=0700
run_case root --tmpfs /Config:mode=0755 -e PUID=0 -e PGID=0
run_case root --read-only -e S6_READ_ONLY_ROOT=1 --tmpfs /run:exec --tmpfs /tmp --tmpfs /Config:uid=911,gid=1001,mode=0700 -e PUID=0 -e PGID=0
run_case root --tmpfs /Config:mode=0755 -e PUID=1000 -e PGID=1000 -e REMAP_AFTER_INIT=1
run_case denied --tmpfs /Config:ro,mode=0755
run_case denied --tmpfs /Config:mode=0755 -e DENY_AFTER_INIT=1
run_case broken_symlink --tmpfs /Config:mode=0755 -e BROKEN_SYMLINK=1
run_case denied --user 1234:2345 --tmpfs /Config:uid=999,gid=999,mode=0700
