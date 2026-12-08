#!/usr/bin/env bash
# Host-side CI media dependencies only. Never skip the media tests.
set -euo pipefail

compatible() {
  command -v ffmpeg >/dev/null 2>&1 || return 1
  local filters
  filters="$(ffmpeg -hide_banner -filters 2>&1)" || return 1
  grep -Eq '[[:space:]]azmq[[:space:]]' <<< "$filters" || return 1
  # Verify real H.264/AAC FLV encoding, not just a version string.
  timeout 15s ffmpeg -hide_banner -loglevel error -nostdin \
    -f lavfi -i 'color=s=160x90:r=10' \
    -f lavfi -i 'anullsrc=channel_layout=stereo:sample_rate=48000' \
    -t 0.2 -c:v libx264 -threads 1 -pix_fmt yuv420p -c:a aac -f flv -y /dev/null
}

if compatible; then
  echo "Reusing compatible FFmpeg from the runner."
else
  echo "Compatible FFmpeg not available; installing from Ubuntu packages."
  # Allow slow hosted mirrors and package configuration to finish.
  # Try existing package indexes first. Refresh only if installation fails.
  if ! sudo timeout --kill-after=30s 300s apt-get -o Acquire::Retries=1 -o Acquire::http::Timeout=15 -o Acquire::https::Timeout=15 install -y --no-install-recommends ffmpeg; then
    echo "Initial FFmpeg install failed; refreshing package indexes and retrying."
    sudo timeout --kill-after=30s 300s apt-get -o Acquire::Retries=1 -o Acquire::http::Timeout=15 -o Acquire::https::Timeout=15 update
    sudo timeout --kill-after=30s 300s apt-get -o Acquire::Retries=1 -o Acquire::http::Timeout=15 -o Acquire::https::Timeout=15 install -y --no-install-recommends ffmpeg
  fi
  compatible || { echo "::error::FFmpeg is missing required CI media capabilities."; exit 1; }
fi
ffmpeg -version
