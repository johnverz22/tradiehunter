#!/usr/bin/env bash
# Swap what tradiehunter.com serves from this folder.
#   ./swap.sh soon   serve the coming-soon page (the full page is kept as live.html)
#   ./swap.sh live   put the full page back
# Safe to run twice. Commit and deploy afterwards.
set -euo pipefail
cd "$(dirname "$0")"
is_soon() { grep -q 'data-page="coming-soon"' index.html; }
case "${1:-}" in
  soon)
    if is_soon; then echo "Already serving the coming-soon page."; exit 0; fi
    mv index.html live.html
    cp coming-soon.html index.html
    echo "index.html is now the coming-soon page. Full site saved as live.html."
    ;;
  live)
    if ! is_soon; then echo "Already serving the full page."; exit 0; fi
    [ -f live.html ] || { echo "live.html not found; restore it from git."; exit 1; }
    mv live.html index.html
    echo "index.html is the full page again."
    ;;
  *) echo "usage: ./swap.sh soon|live"; exit 1 ;;
esac
