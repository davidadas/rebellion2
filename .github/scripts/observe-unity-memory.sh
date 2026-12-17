#!/usr/bin/env bash
# GameCI removes each container on exit. Read the kernel counters while they exist.
set -u
output=$1
trap 'touch "$output/done"' EXIT
started=$(date +%s)
while [[ ! -e "$output/stop" ]]; do
  id=$(docker ps -q --no-trunc --filter ancestor=rebellion2-unity-test:vulkan)
  if [[ -z "$id" || "$id" == "${previous:-}" ]]; then
    sleep 1
    continue
  fi
  suite=$(docker exec "$id" printenv ARTIFACTS_PATH) || continue
  case "$suite" in
    artifacts) suite=playmode ;;
    artifacts/editmode-core|artifacts/editmode-media) suite=${suite#artifacts/} ;;
    *) sleep 1; continue ;;
  esac

  pid=$(docker inspect --format '{{.State.Pid}}' "$id") || continue
  group=$(awk -F: '$1 == "0" {print $3}' "/proc/$pid/cgroup") || continue
  previous=$id
  peak=0
  kills=0
  while [[ -n "$group" && -r "/sys/fs/cgroup$group/memory.events" && ! -e "$output/stop" ]]; do
    if [[ -r "/sys/fs/cgroup$group/memory.peak" ]]; then
      read -r value < "/sys/fs/cgroup$group/memory.peak" || break
      peak=$value
    fi
    value=$(awk '$1 == "oom_kill" {print $2}' "/sys/fs/cgroup$group/memory.events") || break
    kills=${value:-0}
    sleep 1
  done

  # A kill can land after the last sample. Docker retains its OOM event after removal.
  if (( kills > 0 )); then
    verdict="kernel recorded $kills OOM kill(s)"
  elif ! events=$(docker events --since "$started" --until "$(date -u +%FT%T.%NZ)" \
      --filter "container=$id" --filter event=oom --format '{{.Action}}'); then
    verdict="OOM status unavailable"
  elif [[ -n "$events" ]]; then
    verdict="Docker recorded an OOM event"
  else
    verdict="no OOM event recorded"
  fi
  if (( peak > 0 )); then
    usage="observed kernel peak $((peak / 1024 / 1024)) MiB"
  else
    usage="peak unavailable"
  fi
  echo "- $suite: $usage, $verdict." >> "$output/$suite"
done
