#!/bin/sh
# 打印 CHANGELOG.md 里某一版的那一节（不含“## 版本号（日期）”那一行），发版时当 Release 的说明。
# 用法：scripts/changelog.sh 0.2.0。没有这一版时报错退出。
set -eu
version="$1"
notes=$(awk -v heading="## $version（" '
  /^## / { inside = (index($0, heading) == 1); next }
  inside { print }
' "$(dirname "$0")/../CHANGELOG.md" | sed -e '/./,$!d')
if [ -z "$(printf '%s' "$notes" | tr -d '[:space:]')" ]; then
  echo "CHANGELOG.md 里没有 $version 这一版" >&2
  exit 1
fi
printf '%s\n' "$notes"
