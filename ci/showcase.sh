#!/usr/bin/env bash
# The README's poster strip, made by the real plugin in a real Jellyfin: six films, each with different settings
# (btttr.cc style, Studio with everything on, Metallic, Glass, language badges, Original logo language), rendered
# through the plugin's own preview endpoint, then put side by side.
#   ci/showcase.sh <plugin.zip> <outdir>
set -eo pipefail
SRC="$1"; OUT="$2"
mkdir -p "$OUT"
J=http://localhost:8096
AUTH='MediaBrowser Client="ci", Device="ci", DeviceId="ci-showcase", Version="1.0"'

echo "== Jellyfin"
sudo mkdir -p /etc/apt/keyrings
curl -fsSL https://repo.jellyfin.org/jellyfin_team.gpg.key | sudo gpg --dearmor -o /etc/apt/keyrings/jellyfin.gpg
echo "deb [arch=amd64 signed-by=/etc/apt/keyrings/jellyfin.gpg] https://repo.jellyfin.org/ubuntu $(lsb_release -cs) main" | sudo tee /etc/apt/sources.list.d/jellyfin.list >/dev/null
sudo apt-get update -qq
sudo apt-get install -y -qq jellyfin >/dev/null
sudo systemctl stop jellyfin || true
FF=/usr/lib/jellyfin-ffmpeg/ffmpeg

echo "== library"
sudo mkdir -p /srv/media/movies && sudo chown -R "$USER" /srv/media
SUB=$(mktemp --suffix=.srt); printf '1\n00:00:00,000 --> 00:00:01,000\n.\n' > "$SUB"

# film <folder> <file name> <imdb> <title> <year> <WxH> <hdr 0|1> <audio codec> <layout> <audio title> <audio lang> "<more audio langs>" "<subtitle langs>"
film() {
  local folder="$1" file="$2" imdb="$3" title="$4" year="$5" size="$6" hdr="$7" codec="$8" layout="$9" atitle="${10}" alang="${11}" more="${12}" subs="${13}"
  local dir="/srv/media/movies/$folder"; mkdir -p "$dir"
  local args=(-v error -y -f lavfi -i "testsrc2=s=$size:d=1:r=24" -f lavfi -i "anullsrc=r=48000:cl=$layout")
  local n=2 maps=(-map 0:v -map 1:a) meta=(-metadata:s:a:0 "language=$alang" -metadata:s:a:0 "title=$atitle") codecs=(-c:a:0 "$codec")
  local ai=1 si=0 l
  for l in $more; do
    args+=(-f lavfi -i "anullsrc=r=48000:cl=stereo"); maps+=(-map "$n:a"); meta+=(-metadata:s:a:$ai "language=$l"); codecs+=(-c:a:$ai aac); n=$((n+1)); ai=$((ai+1))
  done
  for l in $subs; do
    args+=(-i "$SUB"); maps+=(-map "$n:s"); meta+=(-metadata:s:s:$si "language=$l"); n=$((n+1)); si=$((si+1))
  done
  local video=(-c:v libx264 -preset ultrafast)
  if [ "$hdr" = 1 ]; then
    video=(-c:v libx264 -preset ultrafast -profile:v high10 -pix_fmt yuv420p10le -color_primaries bt2020 -color_trc smpte2084 -colorspace bt2020nc
      -vf "setparams=color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc")
  fi
  $FF "${args[@]}" "${maps[@]}" -t 1 "${video[@]}" "${codecs[@]}" -strict -2 -c:s srt "${meta[@]}" "$dir/$file"
  printf '<movie><title>%s</title><year>%s</year><imdbid>%s</imdbid><uniqueid type="imdb" default="true">%s</uniqueid></movie>' "$title" "$year" "$imdb" "$imdb" > "$dir/movie.nfo"
  echo "$folder: $(/usr/lib/jellyfin-ffmpeg/ffprobe -v error -show_entries stream=codec_type,codec_name,width,height,channels,color_transfer:stream_tags=language,title -of compact "$dir/$file" | tr '\n' ' ')"
}

film "Triple Frontier (2019)" "Triple Frontier (2019).mkv" tt1700845 "Triple Frontier" 2019 3840x2160 1 eac3 5.1 "Dolby Atmos" eng "" ""
film "The Dark Knight (2008)" "The Dark Knight (2008).mkv" tt0468569 "The Dark Knight" 2008 3840x2160 1 truehd 5.1 "Dolby TrueHD" eng "" ""
film "Dune (2021)" "Dune (2021) {edition-IMAX}.mkv" tt1160419 "Dune" 2021 3840x2160 1 eac3 5.1 "Dolby Atmos" eng "" ""
film "Spider-Man Across the Spider-Verse (2023)" "Spider-Man Across the Spider-Verse (2023).mkv" tt9362722 "Spider-Man: Across the Spider-Verse" 2023 3840x2160 1 dca 5.1 "DTS-HD MA + DTS:X" eng "" ""
film "Logan (2017)" "Logan (2017) {edition-Noir}.mkv" tt3315342 "Logan" 2017 3840x2160 1 truehd 5.1 "Dolby TrueHD Atmos" eng "" ""
film "Oppenheimer (2023)" "Oppenheimer (2023).mkv" tt15398776 "Oppenheimer" 2023 3840x2160 1 eac3 5.1 "Dolby Atmos" eng "fre ger" "eng spa fre"
film "Parasite (2019)" "Parasite (2019).mkv" tt6751668 "Parasite" 2019 3840x2160 1 flac 5.1 "FLAC" kor "" "eng"
sudo chmod -R a+rX /srv/media

echo "== plugin"
PLUG=/var/lib/jellyfin/plugins
sudo mkdir -p "$PLUG/Lumiere_showcase" && sudo unzip -o -q "$SRC" -d "$PLUG/Lumiere_showcase"
sudo chown -R jellyfin:jellyfin "$PLUG"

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
api GET /Plugins | python3 -c "import json,sys; [print(p['Name'], p['Version'], p['Status']) for p in json.load(sys.stdin)]"

echo "== library scan"
api POST "/Library/VirtualFolders?name=Movies&collectionType=movies&paths=%2Fsrv%2Fmedia%2Fmovies&refreshLibrary=false" '{"LibraryOptions":{}}' >/dev/null
api POST /Library/Refresh >/dev/null
UID_=$(api GET /Users | python3 -c "import json,sys; print(json.load(sys.stdin)[0]['Id'])")
for i in $(seq 1 150); do
  N=$(api GET "/Items?userId=$UID_&Recursive=true&IncludeItemTypes=Movie&HasTmdbId=true&Limit=0" | python3 -c "import json,sys; print(json.load(sys.stdin)['TotalRecordCount'])")
  RUN=$(api GET "/ScheduledTasks?isHidden=false" | python3 -c "import json,sys; print(sum(1 for t in json.load(sys.stdin) if t.get('State')=='Running'))")
  echo "movies with TMDb ids=$N running=$RUN"; [ "$N" -ge 6 ] && [ "$RUN" = 0 ] && break; sleep 2
done
api GET "/Items?userId=$UID_&Recursive=true&IncludeItemTypes=Movie&Fields=ProviderIds,Path" > "$OUT/items.json"

echo "== posters"
python3 - "$OUT" "$J" "$TOKEN" <<'PY'
import json, sys, urllib.request
out, J, token = sys.argv[1], sys.argv[2], sys.argv[3]
items = {i['Name']: i['Id'] for i in json.load(open(out + '/items.json'))['Items']}
print(items)
base = dict(Style='Studio', Language='English', EnableQualityTags=True, BadgeStyle='Flat', StudioLogo=True, StudioFade=70,
            StudioShowYear=False, EnableGenre=False, EnableRating=False, EnableAgeRating=False, StudioTopTag='None',
            EnableTrendTags=False, ChannelBadges='Off', EnableEdition=False, EnableLanguageBadges=False, BadgeLanguages='',
            RatingSource='Average', ApplyToAllLibraries=True, AutoApplyNewTitles=True)
shots = [
    ('1', 'The Dark Knight', dict(Style='BetterPosters', EnableTrendTags=True, EnableGenre=True, EnableRating=True)),
    ('2', 'Dune', dict(StudioShowYear=True, EnableGenre=True, EnableRating=True, EnableAgeRating=True, StudioTopTag='Studio', ChannelBadges='Always')),
    ('3', 'Spider-Man: Across the Spider-Verse', dict(EnableGenre=True, EnableRating=True, ChannelBadges='Always')),
    ('4', 'Logan', dict(StudioShowYear=True, EnableGenre=True, EnableEdition=True)),
    ('5', 'Oppenheimer', dict(EnableLanguageBadges=True, EnableRating=True, EnableAgeRating=True)),
    ('6', 'Parasite', dict(Language='Original', ChannelBadges='OnlyOther', EnableLanguageBadges=True, StudioShowYear=True, EnableGenre=True)),
]
import os
if os.environ.get('SHOWCASE_SET') == 'shade':
    shots = [('1', 'Triple Frontier', dict(StudioShowYear=True, EnableGenre=True)), ('2', 'Triple Frontier', dict(StudioShowYear=True, EnableGenre=True, AdaptiveShade=True))]
for n, name, extra in shots:
    item = items.get(name)
    if not item:
        print('missing', name); continue
    body = json.dumps(dict(base, **extra)).encode()
    req = urllib.request.Request(f'{J}/BetterPosters/Preview?itemId={item}', data=body, method='POST', headers={
        'Content-Type': 'application/json', 'Authorization': f'MediaBrowser Client="ci", Device="ci", DeviceId="ci-showcase", Version="1.0", Token="{token}"'})
    for attempt in range(3):
        try:
            with urllib.request.urlopen(req, timeout=120) as r:
                open(f'{out}/poster-{n}.jpg', 'wb').write(r.read()); print('ok', name); break
        except Exception as e:
            print('retry', name, e)
PY
ls -la "$OUT"
{ sudo journalctl -u jellyfin --no-pager | grep -iE "lumi.re|exception" || true; } | tail -30 > "$OUT/log.txt"

echo "== strip"
python3 - "$OUT" "$(dirname "$0")/../BetterPosters/Fonts" <<'PY'
import sys, os
from PIL import Image, ImageDraw, ImageFont
out, fonts = sys.argv[1], sys.argv[2]
labels = ['btttr.cc style', 'Studio · everything on', 'DTS:X · channels', 'Edition', 'Audio & subtitle languages', 'Original logo language']
W, H, GAP, PAD, R = 600, 900, 36, 48, 26
if os.environ.get('SHOWCASE_SET') == 'shade':
    labels = ['Shade off', 'Shade on']
font = ImageFont.truetype(os.path.join(fonts, 'FunnelSans-700.ttf'), 30)
count = len([1 for i in range(6) if os.path.exists(f'{out}/poster-{i + 1}.jpg')])
strip = Image.new('RGB', (PAD * 2 + W * count + GAP * (count - 1), PAD + H + 34 + 40 + PAD - 10), (12, 12, 15))
d = ImageDraw.Draw(strip)
for i in range(6):
    p = f'{out}/poster-{i + 1}.jpg'
    if not os.path.exists(p):
        continue
    im = Image.open(p).convert('RGB').resize((W, H), Image.LANCZOS)
    mask = Image.new('L', (W, H), 0); ImageDraw.Draw(mask).rounded_rectangle((0, 0, W - 1, H - 1), R, fill=255)
    x = PAD + i * (W + GAP)
    strip.paste(im, (x, PAD), mask)
    tw = d.textlength(labels[i], font=font)
    d.text((x + (W - tw) / 2, PAD + H + 30), labels[i], font=font, fill=(200, 200, 210))
strip.save(f'{out}/Posters.jpg', quality=90)
print(strip.size)
PY
