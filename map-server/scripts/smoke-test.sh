#!/bin/sh
# Smoke test a running map server (local or production).
#
# Usage:
#   scripts/smoke-test.sh BASE_URL [ORIGIN]
#   e.g. scripts/smoke-test.sh http://localhost:8090
#        scripts/smoke-test.sh https://maps.devhooh.com https://app.example.com
#
# ORIGIN is the browser origin used for the CORS checks (default:
# http://localhost:5173). Prints PASS/FAIL/WARN per check; the exit code is the
# number of failed checks (0 = all passed).
# Requires: curl, python3.
set -u

if [ $# -lt 1 ] || [ -z "$1" ]; then
  echo "usage: smoke-test.sh BASE_URL [ORIGIN]" >&2
  exit 64
fi
BASE_URL="${1%/}"
ORIGIN="${2:-http://localhost:5173}"

for tool in curl python3; do
  command -v "$tool" >/dev/null 2>&1 || { echo "ERROR: $tool not found." >&2; exit 64; }
done

TMP="$(mktemp -d "${TMPDIR:-/tmp}/map-smoke.XXXXXX")"
trap 'rm -rf "$TMP"' EXIT INT TERM

FAILS=0
pass() { echo "PASS  $1"; }
fail() { echo "FAIL  $1${2:+ -- $2}"; FAILS=$((FAILS + 1)); }
warn() { echo "WARN  $1${2:+ -- $2}"; }

# fetch NAME URL [curl args...] -> body in $TMP/NAME.body, headers in
# $TMP/NAME.hdr, status code in $CODE.
fetch() {
  name="$1"; url="$2"; shift 2
  CODE="$(curl -sS --max-time 20 -o "$TMP/$name.body" -D "$TMP/$name.hdr" \
    -w '%{http_code}' "$@" "$url" 2>"$TMP/$name.err")" || CODE="${CODE:-000}"
  [ -n "$CODE" ] || CODE=000
}

# header NAME HEADER -> header value (case-insensitive, last occurrence).
header() {
  tr -d '\r' < "$TMP/$1.hdr" | awk -v h="$2" 'BEGIN { h = tolower(h) ":" }
    tolower(substr($0, 1, length(h))) == h { v = substr($0, length(h) + 1); sub(/^[ \t]+/, "", v) }
    END { print v }'
}

# pyjson NAME EXPR -> runs a Python expression with `d` = parsed JSON body;
# prints the result, non-zero exit when the body is not JSON or EXPR fails.
pyjson() {
  python3 -I -c 'import json, sys
d = json.load(open(sys.argv[1], encoding="utf-8"))
print(eval(sys.argv[2]))' "$TMP/$1.body" "$2" 2>/dev/null
}

echo "Smoke test: $BASE_URL (CORS origin: $ORIGIN)"

# --- Health and redirects -----------------------------------------------------
fetch health "$BASE_URL/health"
if [ "$CODE" = 200 ] && [ "$(tr -d '\r\n' < "$TMP/health.body")" = ok ]; then
  pass "/health -> 200 ok"
else
  fail "/health -> 200 ok" "got $CODE"
fi

fetch root "$BASE_URL/"
loc="$(header root Location)"
case "$CODE:$loc" in
  30[12]:*/demo/) pass "/ -> redirect /demo/" ;;
  *) fail "/ -> redirect /demo/" "got $CODE Location='$loc'" ;;
esac

fetch post "$BASE_URL/health" -X POST
if [ "$CODE" = 405 ]; then pass "POST /health -> 405"; else fail "POST /health -> 405" "got $CODE"; fi

# --- Styles ---------------------------------------------------------------------
for style in bright dark; do
  fetch "style-$style" "$BASE_URL/styles/$style.json"
  check="/styles/$style.json"
  if [ "$CODE" != 200 ]; then
    fail "$check 200" "got $CODE"
    continue
  fi
  if ! pyjson "style-$style" 'd["version"]' >/dev/null; then
    fail "$check valid JSON" ; continue
  fi
  if ! grep -qF "$BASE_URL/tiles/" "$TMP/style-$style.body"; then
    fail "$check references $BASE_URL" ; continue
  fi
  if grep -qF '{{MAP_BASE_URL}}' "$TMP/style-$style.body"; then
    fail "$check has no unrendered {{MAP_BASE_URL}} placeholder" ; continue
  fi
  # Every URL in the style must point to this server (no third-party hosts).
  if ! foreign="$(python3 -I -c '
import re, sys
base = sys.argv[2].rstrip("/") + "/"
text = open(sys.argv[1], encoding="utf-8").read()
bad = sorted({u for u in re.findall(r"https?://[^\s\"]+", text) if not u.startswith(base)})
print(" ".join(bad[:3]))
sys.exit(1 if bad else 0)
' "$TMP/style-$style.body" "$BASE_URL")"; then
    fail "$check only references BASE_URL" "foreign: $foreign" ; continue
  fi
  pass "$check 200, JSON, references BASE_URL, no foreign domains"
done

# --- Tiles (HTTP Range) ---------------------------------------------------------
fetch pmtiles "$BASE_URL/tiles/bolivia.pmtiles" -r 0-126 -H 'Accept-Encoding: gzip' -H "Origin: $ORIGIN"
crange="$(header pmtiles Content-Range)"
cenc="$(header pmtiles Content-Encoding)"
magic="$(head -c 7 "$TMP/pmtiles.body" 2>/dev/null)"
if [ "$CODE" = 206 ] && [ -n "$crange" ] && [ "$magic" = PMTiles ] && [ -z "$cenc" ]; then
  pass "Range bytes=0-126 /tiles/bolivia.pmtiles -> 206 ($crange), PMTiles magic, not gzipped"
else
  fail "Range bytes=0-126 /tiles/bolivia.pmtiles -> 206" "got $CODE Content-Range='$crange' Content-Encoding='$cenc' magic='$magic'"
fi
expose="$(header pmtiles Access-Control-Expose-Headers)"
case "$expose" in
  *Content-Range*) pass "tiles expose Content-Range to CORS clients" ;;
  *) fail "tiles expose Content-Range to CORS clients" "Access-Control-Expose-Headers='$expose'" ;;
esac

fetch font "$BASE_URL/tiles/fonts/Noto%20Sans%20Regular/0-255.pbf"
ctype="$(header font Content-Type)"
case "$CODE:$ctype" in
  200:application/x-protobuf*) pass "font Noto Sans Regular 0-255.pbf -> 200 application/x-protobuf" ;;
  *) fail "font Noto Sans Regular 0-255.pbf -> 200 application/x-protobuf" "got $CODE '$ctype'" ;;
esac

for dir in sprite sprite-dark; do
  for file in sprite.json sprite@2x.json sprite.png sprite@2x.png; do
    name="$dir-$file"
    fetch "$name" "$BASE_URL/tiles/$dir/$file"
    ctype="$(header "$name" Content-Type)"
    case "$file" in
      *.json)
        if [ "$CODE" = 200 ] && pyjson "$name" 'len(d)' >/dev/null; then
          pass "/tiles/$dir/$file -> 200 JSON"
        else
          fail "/tiles/$dir/$file -> 200 JSON" "got $CODE '$ctype'"
        fi ;;
      *.png)
        case "$CODE:$ctype" in
          200:image/png*) pass "/tiles/$dir/$file -> 200 image/png" ;;
          *) fail "/tiles/$dir/$file -> 200 image/png" "got $CODE '$ctype'" ;;
        esac ;;
    esac
  done
done

# --- CORS -----------------------------------------------------------------------
fetch cors "$BASE_URL/styles/bright.json" -H "Origin: $ORIGIN"
acao="$(header cors Access-Control-Allow-Origin)"
if [ "$CODE" = 200 ] && { [ "$acao" = "$ORIGIN" ] || [ "$acao" = "*" ]; }; then
  pass "CORS GET Origin $ORIGIN -> Access-Control-Allow-Origin: $acao"
else
  fail "CORS GET Origin $ORIGIN -> Access-Control-Allow-Origin" "got $CODE '$acao'"
fi

fetch preflight "$BASE_URL/tiles/bolivia.pmtiles" -X OPTIONS -H "Origin: $ORIGIN" \
  -H 'Access-Control-Request-Method: GET' -H 'Access-Control-Request-Headers: range'
acao="$(header preflight Access-Control-Allow-Origin)"
acah="$(header preflight Access-Control-Allow-Headers)"
case "$CODE:$acah" in
  204:*Range*)
    if [ "$acao" = "$ORIGIN" ] || [ "$acao" = "*" ]; then
      pass "CORS preflight OPTIONS -> 204, allows Range"
    else
      fail "CORS preflight OPTIONS -> 204" "Access-Control-Allow-Origin='$acao'"
    fi ;;
  *) fail "CORS preflight OPTIONS -> 204, allows Range" "got $CODE Allow-Headers='$acah'" ;;
esac

# --- OSRM -----------------------------------------------------------------------
fetch osrm "$BASE_URL/osrm/route/v1/driving/-63.1821,-17.7834;-63.1561,-17.7600?overview=false"
osrm="$(pyjson osrm 'd["code"] + " " + str(d["routes"][0]["distance"]) + " " + str(d["routes"][0]["duration"])')"
case "$CODE:$osrm" in
  200:Ok\ *)
    dist="$(echo "$osrm" | cut -d' ' -f2)"
    if python3 -I -c 'import sys; sys.exit(0 if float(sys.argv[1]) > 0 else 1)' "$dist"; then
      pass "OSRM route Santa Cruz -> Ok, distance ${dist} m"
    else
      fail "OSRM route Santa Cruz distance > 0" "distance $dist"
    fi ;;
  *) fail "OSRM route Santa Cruz -> code Ok" "got $CODE $(head -c 200 "$TMP/osrm.body" 2>/dev/null)" ;;
esac

# --- Photon ---------------------------------------------------------------------
fetch photon "$BASE_URL/photon/api?q=Santa%20Cruz&limit=1"
count="$(pyjson photon 'len(d["features"])')"
first="$(pyjson photon 'd["features"][0]["properties"].get("name", "")')"
if [ "$CODE" = 200 ] && [ "${count:-0}" -ge 1 ] 2>/dev/null; then
  pass "Photon search 'Santa Cruz' -> $count feature(s) ($first)"
else
  fail "Photon search 'Santa Cruz' -> >=1 feature" "got $CODE $(head -c 200 "$TMP/photon.body" 2>/dev/null)"
fi

# --- Demo -----------------------------------------------------------------------
fetch demo "$BASE_URL/demo/"
if [ "$CODE" = 404 ]; then
  warn "/demo/ not available yet (404); demo checks skipped"
elif [ "$CODE" != 200 ]; then
  fail "/demo/ -> 200" "got $CODE"
elif python3 -I -c 'import re, sys
html = open(sys.argv[1], encoding="utf-8", errors="replace").read()
pat = r"<(?:script|link|img|iframe)\b[^>]*\b(?:src|href)\s*=\s*[\"\x27]?\s*(?:https?:)?//"
sys.exit(1 if re.search(pat, html, re.I) else 0)' "$TMP/demo.body"; then
  pass "/demo/ -> 200, no external script/link sources"
else
  fail "/demo/ has no external script/link sources" "found http(s):// or protocol-relative src/href"
fi
if [ "$CODE" != 404 ]; then
  fetch demo-redirect "$BASE_URL/demo"
  loc="$(header demo-redirect Location)"
  case "$CODE:$loc" in
    30[12]:*/demo/) pass "/demo -> redirect /demo/" ;;
    *) fail "/demo -> redirect /demo/" "got $CODE Location='$loc'" ;;
  esac
  # App files must not load anything from other hosts (vendor files are
  # excluded: their comments contain documentation URLs).
  for file in app.js styles.css; do
    name="demo-$file"
    fetch "$name" "$BASE_URL/demo/$file"
    ctype="$(header "$name" Content-Type)"
    case "$file:$ctype" in
      *.js:application/javascript* | *.js:text/javascript* | *.css:text/css*) mime_ok=1 ;;
      *) mime_ok=0 ;;
    esac
    if [ "$CODE" != 200 ] || [ "$mime_ok" != 1 ]; then
      fail "/demo/$file -> 200 with correct MIME" "got $CODE '$ctype'"
    elif grep -qE 'https?://' "$TMP/$name.body"; then
      fail "/demo/$file has no external http(s) references" "$(grep -oE 'https?://[^\"'\'' )]*' "$TMP/$name.body" | head -3 | tr '\n' ' ')"
    else
      pass "/demo/$file -> 200 $ctype, no external http(s) references"
    fi
  done
fi

echo
if [ "$FAILS" -eq 0 ]; then
  echo "RESULT: all checks passed"
else
  echo "RESULT: $FAILS check(s) failed"
fi
[ "$FAILS" -gt 255 ] && FAILS=255
exit "$FAILS"
