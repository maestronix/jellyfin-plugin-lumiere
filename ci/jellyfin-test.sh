#!/usr/bin/env bash
# Real Jellyfin 12 on the CI machine: a tiny library (a 4K HDR10 + Dolby Digital film, a 1080p film, a show),
# the plugin installed (from a zip, or from a plugin repository like a user would), the poster task run,
# and the resulting posters saved to $OUT so they can be looked at.
#   ci/jellyfin-test.sh zip <plugin.zip> <outdir>
#   ci/jellyfin-test.sh repo <manifest url> <outdir>
set -eo pipefail
MODE="$1"; SRC="$2"; OUT="$3"
mkdir -p "$OUT"
J=http://localhost:8096
AUTH='MediaBrowser Client="ci", Device="ci", DeviceId="ci-bp", Version="1.0"'
GUID=066ff97a-0628-4d1d-b256-840f1e25f8df

echo "== Jellyfin"
sudo mkdir -p /etc/apt/keyrings
curl -fsSL https://repo.jellyfin.org/jellyfin_team.gpg.key | sudo gpg --dearmor -o /etc/apt/keyrings/jellyfin.gpg
echo "deb [arch=amd64 signed-by=/etc/apt/keyrings/jellyfin.gpg] https://repo.jellyfin.org/ubuntu $(lsb_release -cs) main" | sudo tee /etc/apt/sources.list.d/jellyfin.list >/dev/null
sudo apt-get update -qq
sudo apt-get install -y -qq jellyfin >/dev/null
sudo systemctl stop jellyfin || true
dpkg -l | grep -i jellyfin-server | awk '{print $2, $3}' | tee "$OUT/jellyfin-version.txt"
FF=/usr/lib/jellyfin-ffmpeg/ffmpeg

echo "== library"
sudo mkdir -p /srv/media/movies /srv/media/shows && sudo chown -R "$USER" /srv/media
M1="/srv/media/movies/The Shawshank Redemption (1994)"; mkdir -p "$M1"
$FF -v error -y -f lavfi -i "testsrc2=s=3840x2160:d=1:r=24" -f lavfi -i "anullsrc=r=48000:cl=5.1" -t 1 \
  -c:v libx264 -preset ultrafast -profile:v high10 -pix_fmt yuv420p10le \
  -color_primaries bt2020 -color_trc smpte2084 -colorspace bt2020nc -vf "setparams=color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc" -c:a eac3 -b:a 384k "$M1/The Shawshank Redemption (1994).mkv"
/usr/lib/jellyfin-ffmpeg/ffprobe -v error -select_streams v -show_entries stream=color_transfer,color_primaries,pix_fmt -of compact "$M1/The Shawshank Redemption (1994).mkv" | tee "$OUT/hdr-probe.txt"
printf '<movie><title>The Shawshank Redemption</title><year>1994</year><imdbid>tt0111161</imdbid><uniqueid type="imdb" default="true">tt0111161</uniqueid></movie>' > "$M1/movie.nfo"
M2="/srv/media/movies/Inception (2010)"; mkdir -p "$M2"
$FF -v error -y -f lavfi -i "testsrc2=s=1920x800:d=1:r=24" -f lavfi -i "anullsrc=r=48000:cl=stereo" -t 1 -c:v libx264 -preset ultrafast -c:a aac "$M2/Inception (2010).mkv"
$FF -v error -y -f lavfi -i "color=c=0xff00aa:s=600x900" -frames:v 1 "$M2/folder.jpg"
md5sum "$M2/folder.jpg" | cut -d' ' -f1 > "$OUT/folder-original.md5"
printf '<movie><title>Inception</title><year>2010</year><imdbid>tt1375666</imdbid><uniqueid type="imdb" default="true">tt1375666</uniqueid></movie>' > "$M2/movie.nfo"
# a film with two versions (4K + 1080p) and a hand-made folder.jpg: every version must get the poster, and the
# folder.jpg must be kept and come back with "Restore original posters"
M3="/srv/media/movies/Arrival (2016)"; mkdir -p "$M3"
$FF -v error -y -f lavfi -i "testsrc2=s=3840x2160:d=1:r=24" -f lavfi -i "anullsrc=r=48000:cl=stereo" -t 1 -c:v libx264 -preset ultrafast -c:a aac "$M3/Arrival (2016) - 2160p.mkv"
$FF -v error -y -f lavfi -i "testsrc2=s=1920x1080:d=1:r=24" -f lavfi -i "anullsrc=r=48000:cl=stereo" -t 1 -c:v libx264 -preset ultrafast -c:a aac "$M3/Arrival (2016) - 1080p.mkv"
printf '<movie><title>Arrival</title><year>2016</year><imdbid>tt2543164</imdbid><uniqueid type="imdb" default="true">tt2543164</uniqueid></movie>' > "$M3/movie.nfo"
S="/srv/media/shows/Breaking Bad (2008)"; mkdir -p "$S/Season 01"
printf '<tvshow><title>Breaking Bad</title><year>2008</year><imdbid>tt0903747</imdbid><uniqueid type="imdb" default="true">tt0903747</uniqueid></tvshow>' > "$S/tvshow.nfo"
$FF -v error -y -f lavfi -i "testsrc2=s=1280x720:d=1:r=24" -f lavfi -i "anullsrc=r=48000:cl=stereo" -t 1 -c:v libx264 -preset ultrafast -c:a aac "$S/Season 01/Breaking Bad S01E01.mkv"
sudo chmod -R a+rX /srv/media
sudo chown -R jellyfin:jellyfin "$M2" "$M3"   # writable, like a real library: artwork saved into the media folder overwrites folder.jpg

echo "== plugin"
PLUG=/var/lib/jellyfin/plugins
if [ "$MODE" = zip ]; then
  sudo mkdir -p "$PLUG/BetterPostersQualityFix_ci" && sudo unzip -o -q "$SRC" -d "$PLUG/BetterPostersQualityFix_ci"
  sudo chown -R jellyfin:jellyfin "$PLUG"
fi

start() {
  sudo systemctl start jellyfin
  for i in $(seq 1 120); do curl -fs $J/System/Info/Public >/dev/null 2>&1 && return 0; sleep 1; done
  sudo journalctl -u jellyfin --no-pager | tail -50; exit 1
}
api() { # method path [json]
  local m=$1 p=$2 d=${3:-} i out rc
  for i in $(seq 1 60); do
    if [ -n "$d" ]; then out=$(curl -sS -f -X "$m" "$J$p" -H "Authorization: $AUTH${TOKEN:+, Token=\"$TOKEN\"}" -H 'Content-Type: application/json' -d "$d" 2>&1) && rc=0 || rc=$?
    else out=$(curl -sS -f -X "$m" "$J$p" -H "Authorization: $AUTH${TOKEN:+, Token=\"$TOKEN\"}" 2>&1) && rc=0 || rc=$?; fi
    if [ $rc -eq 0 ]; then printf '%s' "$out"; return 0; fi
    if [ $rc -ne 7 ] && [ $rc -ne 52 ] && [ $rc -ne 56 ] && ! echo "$out" | grep -q " 503"; then echo "API $m $p failed: $out" >&2; return $rc; fi
    sleep 1
  done
  return 7
}
start

echo "== setup"
TOKEN=""
api POST /Startup/Configuration '{"UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}' >/dev/null
api GET /Startup/User >/dev/null || true
api POST /Startup/User '{"Name":"ci","Password":"ci"}' >/dev/null
api POST /Startup/Complete >/dev/null
TOKEN=$(api POST /Users/AuthenticateByName '{"Username":"ci","Pw":"ci"}' | python3 -c "import json,sys; print(json.load(sys.stdin)['AccessToken'])")

if [ "$MODE" = repo ]; then
  echo "== install from the plugin repository: $SRC"
  api POST /Repositories "[{\"Name\":\"Better Posters QF\",\"Url\":\"$SRC\",\"Enabled\":true}]" >/dev/null
  api GET /Repositories | tee "$OUT/repositories.json"; echo
  VER=""
  for i in $(seq 1 20); do
    api GET "/Packages" > "$OUT/packages.json" || true
    VER=$(python3 -c "import json; p=[x for x in json.load(open('$OUT/packages.json')) if x.get('guid','').lower().replace('-','')=='$GUID'.replace('-','')]; print(p[0]['versions'][0]['version'] if p else '')" 2>/dev/null || true)
    [ -n "$VER" ] && break; sleep 3
  done
  if [ -z "$VER" ]; then
    echo "::error::plugin not in the catalog"; python3 -c "import json; [print(x.get('name'), x.get('guid')) for x in json.load(open('$OUT/packages.json'))]" | head -20
    curl -sS "$SRC" | head -c 400; echo; sudo journalctl -u jellyfin --no-pager | grep -i "repositor\|manifest\|package" | tail -20; exit 1
  fi
  echo "newest in catalog: $VER" | tee "$OUT/install.txt"
  api POST "/Packages/Installed/Lumi%C3%A8re?assemblyGuid=$GUID&version=$VER" >/dev/null
  for i in $(seq 1 60); do ls $PLUG 2>/dev/null | grep -qiE "Lumi|Better" && break; sleep 2; done
  ls -la $PLUG | tee -a "$OUT/install.txt"
  sudo systemctl restart jellyfin; sleep 3; start
fi

api GET /Plugins | python3 -c "import json,sys; [print(p['Name'], p['Version'], p['Status']) for p in json.load(sys.stdin)]" | tee "$OUT/plugins.txt"
grep -q "Lumi.re.* Active" "$OUT/plugins.txt" || { echo "::error::plugin not active"; sudo journalctl -u jellyfin --no-pager | grep -i -B2 -A10 "better\|exception" | tail -80; exit 1; }

echo "== libraries"
api POST "/Library/VirtualFolders?name=Movies&collectionType=movies&paths=%2Fsrv%2Fmedia%2Fmovies&refreshLibrary=false" '{"LibraryOptions":{"SaveLocalMetadata":true}}' >/dev/null
api POST "/Library/VirtualFolders?name=Shows&collectionType=tvshows&paths=%2Fsrv%2Fmedia%2Fshows&refreshLibrary=false" '{"LibraryOptions":{}}' >/dev/null
api POST /Library/Refresh >/dev/null
UID_=$(api GET /Users | python3 -c "import json,sys; print(json.load(sys.stdin)[0]['Id'])")
for i in $(seq 1 120); do
  N=$(api GET "/Items?userId=$UID_&Recursive=true&IncludeItemTypes=Movie,Series&HasImdbId=true&Limit=0" | python3 -c "import json,sys; print(json.load(sys.stdin)['TotalRecordCount'])")
  RUN=$(api GET "/ScheduledTasks?isHidden=false" | python3 -c "import json,sys; print(sum(1 for t in json.load(sys.stdin) if t.get('State')=='Running'))")
  echo "titles=$N running=$RUN"; [ "$N" -ge 4 ] && [ "$RUN" = 0 ] && break; sleep 2
done

if [ "$MODE" = zip ]; then
  echo "== turn on backdrops and episode thumbnails"
  api GET "/Plugins/$GUID/Configuration" > "$OUT/config.json"
  python3 -c "import json; c=json.load(open('$OUT/config.json')); c.update(EnableBackdrops=True, EnableEpisodeCards=True); json.dump(c, open('$OUT/config-new.json','w'))"
  api POST "/Plugins/$GUID/Configuration" "$(cat "$OUT/config-new.json")" >/dev/null
fi

echo "== poster task"
TASK=$(api GET "/ScheduledTasks?isHidden=false" | python3 -c "import json,sys; print([t['Id'] for t in json.load(sys.stdin) if t['Key']=='BetterPostersQualityFixUpdate'][0])")
api POST "/ScheduledTasks/Running/$TASK" >/dev/null
sleep 3
for i in $(seq 1 120); do
  ST=$(api GET "/ScheduledTasks/$TASK" | python3 -c "import json,sys; t=json.load(sys.stdin); print(t['State'], (t.get('LastExecutionResult') or {}).get('Status'))")
  echo "$ST"; case "$ST" in Idle*) break;; esac; sleep 2
done
api GET "/ScheduledTasks/$TASK" > "$OUT/task.json"
[ "$MODE" = zip ] && { api GET "/BetterPosters/Status" | tee "$OUT/status.json"; echo; }
{ sudo journalctl -u jellyfin --no-pager | grep -iE "lumi.re|better posters" || true; } | tail -20 | tee "$OUT/log.txt"

echo "== posters"
api GET "/Items?userId=$UID_&Recursive=true&IncludeItemTypes=Movie,Series,Season,BoxSet&Fields=ProviderIds,MediaStreams" > "$OUT/items.json"
python3 - "$OUT/items.json" <<'PY' > "$OUT/ids.txt"
import json,sys
for it in json.load(open(sys.argv[1]))['Items']:
    print(it['Id'], it['Name'].replace(' ','_'), it.get('ImageTags',{}).get('Primary',''))
PY
cat "$OUT/ids.txt"
while read -r ID NAME TAG; do
  curl -sS -f "$J/Items/$ID/Images/Primary?tag=$TAG" -o "$OUT/poster-$NAME.jpg" || echo "no poster for $NAME"
done < "$OUT/ids.txt"
ls -la "$OUT"
if [ "$MODE" = zip ]; then
  echo "== backdrops and episode thumbnails"
  api GET "/Items?userId=$UID_&Recursive=true&IncludeItemTypes=Movie,Series,Episode&Fields=ProviderIds" > "$OUT/art-items.json"
  python3 - "$OUT/art-items.json" <<'PY' > "$OUT/art-ids.txt"
import json,sys
for it in json.load(open(sys.argv[1]))['Items']:
    t = it.get('BackdropImageTags') or []
    kind = 'Primary' if it['Type'] == 'Episode' else 'Backdrop/0'
    tag = it.get('ImageTags',{}).get('Primary','') if it['Type'] == 'Episode' else (t[0] if t else '')
    print(it['Id'], it['Type'], it['Name'].replace(' ','_'), kind, tag)
PY
  cat "$OUT/art-ids.txt"
  while read -r ID TYPE NAME KIND TAG; do
    [ -n "$TAG" ] && curl -sS -f "$J/Items/$ID/Images/$KIND?tag=$TAG" -o "$OUT/art-$TYPE-$NAME.jpg" || echo "no $KIND for $NAME"
  done < "$OUT/art-ids.txt"
  python3 - "$OUT" <<'PY' | tee "$OUT/art-sizes.txt"
import glob,struct,sys
def size(p):
    d=open(p,'rb').read(); i=2
    while i < len(d):
        m=d[i+1]; L=struct.unpack('>H',d[i+2:i+4])[0]
        if m in (0xC0,0xC2): return struct.unpack('>HH',d[i+5:i+9])[::-1]
        i+=2+L
for p in sorted(glob.glob(sys.argv[1]+'/art-*.jpg')): print(p.split('/')[-1], size(p))
PY
  grep -q "art-Episode-.*(1920, 1080)" "$OUT/art-sizes.txt" || { echo "::error::no 1920x1080 episode thumbnail"; exit 1; }
  grep -qE "art-(Movie|Series)-.*\((1920|2560|3840|[2-9][0-9]{3}), " "$OUT/art-sizes.txt" || { echo "::error::no TMDb backdrop"; exit 1; }
fi

if [ "$MODE" = zip ]; then
  echo "== poster picker"
  api GET "/BetterPosters/Picker/Find?q=Shawshank" | tee "$OUT/picker-find.json"; echo
  SID=$(python3 -c "import json; r=json.load(open('$OUT/picker-find.json')); r=[{k[0].lower()+k[1:]:v for k,v in x.items()} for x in r]; print(r[0]['id'])")
  api GET "/BetterPosters/Picker/$SID" > "$OUT/picker-posters.json"
  python3 - "$OUT/picker-posters.json" <<'PY' > "$OUT/picker-choice.txt"
import json,sys
d=json.load(open(sys.argv[1])); low=lambda o:{k[0].lower()+k[1:]:v for k,v in o.items()}
ps=[low(p) for p in d.get('posters', d.get('Posters', []))]
print(len(ps), file=sys.stderr)
p=[p for p in ps if p['language']=='en'][1] if len([p for p in ps if p['language']=='en'])>1 else ps[-1]
print(p['path'], 'false' if p['language'] else 'true')
PY
  read -r PPATH PTEXTLESS < "$OUT/picker-choice.txt"
  curl -sS -f "$J/Items/$SID/Images/Primary" -o "$OUT/picker-before.jpg"
  api POST "/BetterPosters/Picker/$SID" "{\"Path\":\"$PPATH\",\"Textless\":$PTEXTLESS}" >/dev/null || { echo "::error::picking a poster failed"; exit 1; }
  sleep 2
  curl -sS -f "$J/Items/$SID/Images/Primary" -o "$OUT/picker-after.jpg"
  [ "$(md5sum < "$OUT/picker-before.jpg")" != "$(md5sum < "$OUT/picker-after.jpg")" ] || { echo "::error::the picked poster wasn't put on"; exit 1; }
  api GET "/BetterPosters/Picker/Pinned" | tee "$OUT/picker-pinned.json"; echo
  grep -qi "$SID" "$OUT/picker-pinned.json" || { echo "::error::the pick isn't listed"; exit 1; }
  api DELETE "/BetterPosters/Picker/$SID" >/dev/null
  api GET "/BetterPosters/Picker/Pinned" | grep -q '^\[\]$' || { echo "::error::back to automatic didn't clear the pick"; exit 1; }
  echo "picker works: picked $PPATH, then back to automatic"
fi

echo "== versions and originals"
ARR=$(python3 -c "import json; print([i['Id'] for i in json.load(open('$OUT/items.json'))['Items'] if i['Name']=='Arrival'][0])")
api GET "/Items/$ARR?userId=$UID_&Fields=MediaSources" > "$OUT/arrival.json" 2>/dev/null || api GET "/Users/$UID_/Items/$ARR?Fields=MediaSources" > "$OUT/arrival.json"
python3 -c "import json; d=json.load(open('$OUT/arrival.json')); print('\n'.join(s['Id'] for s in d.get('MediaSources',[])))" > "$OUT/arrival-versions.txt"
cat "$OUT/arrival-versions.txt"
[ "$(wc -l < "$OUT/arrival-versions.txt")" -ge 2 ] || { echo "::error::Arrival's two files weren't merged into one film with two versions"; exit 1; }
while read -r V; do
  curl -sS -f "$J/Items/$V/Images/Primary" -o "$OUT/arrival-$V.jpg" || { echo "::error::version $V has no poster"; exit 1; }
done < "$OUT/arrival-versions.txt"
echo "every version has a poster"
api GET "/BetterPosters/Originals" | tee "$OUT/originals.json"; echo
python3 -c "import json; o=json.load(open('$OUT/originals.json')); assert o['kept']>=1, o" || { echo "::error::the hand-made folder.jpg wasn't kept"; exit 1; }
sudo ls -la "$M2" | tee "$OUT/inception-folder-before-restore.txt"
echo "folder.jpg now: $(sudo md5sum "$M2/folder.jpg" | cut -d' ' -f1)" 
api POST "/BetterPosters/Restore" >/dev/null || true
for i in $(seq 1 60); do api GET "/BetterPosters/Originals" > "$OUT/originals-after.json"; grep -q '"restoring":false' "$OUT/originals-after.json" && break; sleep 1; done
cat "$OUT/originals-after.json"; echo
grep -q '"paused":true' "$OUT/originals-after.json" || { echo "::error::not paused after restoring"; exit 1; }
sudo ls -la "$M2" | tee "$OUT/inception-folder-after-restore.txt"
ORIGINAL=$(cat "$OUT/folder-original.md5")
# the hand-made poster is back: as folder.jpg, or as the poster file Jellyfin saves the film's poster to
FOUND=""
for f in "$M2"/*.jpg; do [ "$(sudo md5sum "$f" | cut -d' ' -f1)" = "$ORIGINAL" ] && FOUND="$f"; done
echo "original $ORIGINAL found in: ${FOUND:-nothing}"
[ -n "$FOUND" ] || { echo "::error::the original folder.jpg didn't come back"; exit 1; }
echo "original poster restored"

grep -q '"Status":"Completed"' "$OUT/task.json" || { echo "::error::task did not complete"; cat "$OUT/task.json"; exit 1; }
[ "$MODE" != zip ] || grep -qi '"running":false' "$OUT/status.json" || { echo "::error::status endpoint"; cat "$OUT/status.json"; exit 1; }
