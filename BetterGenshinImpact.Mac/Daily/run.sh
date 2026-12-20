#!/bin/bash
# 应用包只读。资源取自本次构建，账户设置与执行记录保存在本机。
set -euo pipefail
umask 077
macos="$(cd "$(dirname "$0")/../../MacOS" && pwd)"
export BGI_STATE="${BGI_STATE:-$HOME/Library/Application Support/BetterGI-Daily/worker}"
export DYLD_LIBRARY_PATH="$macos"
mkdir -p "$BGI_STATE"/{data/User,logs,ref,templates}
cd "$BGI_STATE/data"
for dir in Assets GameTask dicts; do
  if [[ -L "$dir" ]]; then
    if [[ "$(readlink "$dir")" == "$macos/$dir" ]]; then continue; fi
    unlink "$dir"
  fi
  if [[ -e "$dir" ]]; then echo "保留现有目录，请检查资源路径 $dir" >&2; exit 1; fi
  ln -s "$macos/$dir" "$dir"
done
if [[ -x "${DOTNET_ROOT:-}/dotnet" ]]; then
  exec "$DOTNET_ROOT/dotnet" "$macos/Daily.dll" "$@"
fi
exec dotnet "$macos/Daily.dll" "$@"
