#!/bin/sh
set -eu
cd /app
dotnet GeoCapture.Api.dll migrate-all
exec dotnet GeoCapture.Api.dll --urls "http://0.0.0.0:${PORT:-10000}"