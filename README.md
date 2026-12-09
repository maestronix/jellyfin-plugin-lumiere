<div align="center">

<img src="Assets/Catalog.png" alt="Lumière by ushereats" width="100%" />

### Studio-style posters for Jellyfin, with badges that tell the truth.

Clean artwork, the title's own logo, and quality badges read from the file you actually have. Plus 4K backdrops and clean episode thumbnails if you want them.

[![Active servers](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fushereats%2Fjellyfin-plugin-lumiere%2Fstats%2Fservers.json&style=flat-square&logo=jellyfin&logoColor=F43F5E&cacheSeconds=3600)](#faq)
[![Release](https://img.shields.io/github/v/release/ushereats/jellyfin-plugin-lumiere?style=flat-square&logo=github&logoColor=F43F5E&label=Release&color=F43F5E)](https://github.com/ushereats/jellyfin-plugin-lumiere/releases/latest)
[![Jellyfin](https://img.shields.io/badge/Jellyfin-12.x-00A4DC?style=flat-square&logo=jellyfin&logoColor=00A4DC)](https://jellyfin.org)
[![License](https://img.shields.io/github/license/ushereats/jellyfin-plugin-lumiere?style=flat-square&label=License&color=14B8A6)](./LICENSE.md)
[![AI](https://img.shields.io/badge/AI-assisted-5786FE?style=flat-square&logo=anthropic&logoColor=5786FE)](https://github.com/ushereats/jellyfin-plugin-lumiere)

**[Install](#install)** &nbsp;·&nbsp; **[Features](#features)** &nbsp;·&nbsp; **[Badges](#badges)** &nbsp;·&nbsp; **[Settings](#settings)** &nbsp;·&nbsp; **[FAQ](#faq)**

<br />

<img src="Assets/Posters.jpg" alt="Six posters made by Lumière, each with different settings" width="100%" />

<sub>Every poster above was made by Lumière in a real Jellyfin, with the default badge style.</sub>

</div>

<br />

## Features

<table>
  <tr>
    <td width="33%" valign="top">
      <h3>Studio posters</h3>
      Clean, textless artwork with the title's official logo over a soft fade, plus a tidy info line. Movies, shows, seasons and collections.
    </td>
    <td width="33%" valign="top">
      <h3>Badges that tell the truth</h3>
      Read from <b>your file</b>, not a database. A 1080p file never shows 4K. HDR10+, Dolby Vision, Atmos, DTS:X, IMAX, 3D and more.
    </td>
    <td width="33%" valign="top">
      <h3>Live preview</h3>
      See every change on one of your own movies as you flip options, before anything is saved.
    </td>
  </tr>
  <tr>
    <td valign="top">
      <h3>Hands-off</h3>
      New titles get their poster the moment they arrive. The rest of your library updates nightly, only redoing what changed.
    </td>
    <td valign="top">
      <h3>Any language</h3>
      17 logo languages, each film's <b>original</b> (Korean for Parasite, Japanese for anime), or each library's own.
    </td>
    <td valign="top">
      <h3>Make it yours</h3>
      Three badge styles, your own badge images, channels, editions, and audio & subtitle languages. All optional.
    </td>
  </tr>
  <tr>
    <td valign="top">
      <h3>4K backdrops</h3>
      TMDb's best textless backdrop, 4K when there is one, with an optional soft fade. Never swapped for a smaller one.
    </td>
    <td valign="top">
      <h3>Episode thumbnails</h3>
      A clean 1080p still for every episode in place of a random frame, with an optional "S1 · E3" title card.
    </td>
    <td valign="top">
      <h3>Pick any poster</h3>
      Don't like a poster? Pick any of TMDb's for that title, or keep your own from Jellyfin, with the badges on top.
    </td>
  </tr>
  <tr>
    <td valign="top" colspan="3">
      <h3>Undo anytime</h3>
      Every image it replaces is kept. One button puts them all back. Lock a title or tag it <code>lumiere-skip</code> to keep it as is.
    </td>
  </tr>
</table>

<br />

## Install

**1.** In Jellyfin, open **Dashboard → Plugins → Repositories** and add:

```text
https://raw.githubusercontent.com/ushereats/jellyfin-plugin-lumiere/main/manifest.json
```

**2.** Open **Catalog**, install **Lumière**, and restart Jellyfin.

That's it. New titles get posters straight away and the rest of the library is done overnight.

> [!TIP]
> Don't want to wait? Open the plugin's settings and press <kbd>Update posters now</kbd>.

> [!IMPORTANT]
> Requires **Jellyfin 12.x**. If you use Better Posters, uninstall it first so the two don't fight over the same posters.

> [!NOTE]
> Lumière keeps a copy of every image it replaces, so you can put your originals back any time with one button. Want to keep a title's own poster? Lock it in Jellyfin or tag it `lumiere-skip`.

> [!TIP]
> Backdrops and episode thumbnails are off by default. Turn them on under **Backdrops & episodes** in the settings.

<details>
<summary><b>Manual install</b></summary>
<br />

1. Download the latest `lumiere_*.zip` from [Releases](https://github.com/ushereats/jellyfin-plugin-lumiere/releases/latest).
2. Stop Jellyfin.
3. Extract it into a `Lumiere` folder inside your Jellyfin `plugins` folder.
4. Start Jellyfin.

</details>

<details>
<summary><b>Build from source</b></summary>
<br />

With the .NET 10 SDK:

```shell
dotnet publish BetterPosters/BetterPosters.csproj -c Release -o out
```

Copy `BetterPosters.dll` and the `SixLabors.*.dll` files from `out` into a `Lumiere` folder inside your Jellyfin `plugins` folder, then restart Jellyfin.

</details>

<br />

## Badges

<img src="Assets/Badges.jpg" alt="Badge rows from real Lumière posters" width="100%" />

| Badge | Shows | Comes from |
|:--|:--|:--|
| **Resolution** | 4K · 1440p · 1080p · 720p · SD | The video track |
| **HDR** | HDR · HDR10+ · HLG · Dolby Vision | The video track |
| **Audio** | Dolby Atmos · TrueHD · Digital+ · Digital · DTS:X · DTS-HD MA · DTS | The best audio track |
| **IMAX** | IMAX | "IMAX" in the file, folder or version name |
| **3D** | 3D | Jellyfin's 3D format (`3D`, `HSBS`, `HOU`, `MVC` in the file name) |
| **Channels** <sup>optional</sup> | 7.1 · 5.1 · 2.0 | The best audio track, always or only for non-Dolby/DTS audio |
| **Edition** <sup>optional</sup> | Extended Edition · Director's Cut · … | `{edition-…}` tag or the file name |
| **Languages** <sup>optional</sup> | Audio EN FR · CC EN ES | Audio and subtitle tracks, only the ones you pick |

> [!NOTE]
> When a file has several audio tracks, the best one gets the badge: Atmos, then DTS:X, DTS-HD MA, TrueHD, DTS, Digital+, Digital.

Badges come in **Flat** (default), **Metallic** or **Glass**, and you can upload your own image for any of them.

<br />

## Why not Better Posters?

Lumière started as a fork of [Better Posters](https://github.com/neurekadev/better-posters). Better Posters takes **4K / HDR** from btttr.cc's database, which goes by what releases exist, not the file you have, so a 1080p file can still show **4K HDR**.

| | Better Posters | Lumière |
|:--|:--|:--|
| **Quality badges** | btttr.cc's guess | Read from your file |
| **Audio** | — | Dolby Atmos, TrueHD, DTS:X, DTS-HD MA… |
| **IMAX, 3D, edition** | — | ✓ |
| **Artwork** | btttr.cc posters | Clean TMDb artwork + logo, or btttr.cc |
| **Logo language** | One | 17, each title's original, or each library's own |
| **Seasons & collections** | — | Their own posters |
| **Backdrops** | — | TMDb's best textless backdrop, up to 4K |
| **Episode thumbnails** | — | Clean 1080p stills with an optional title card |
| **Keep originals & restore** | — | ✓ |
| **Pick a poster per title** | — | ✓ |
| **Live preview** | — | ✓ |
| **Every Jellyfin app** | ✓ | ✓ (badges are part of the image) |

<br />

## Settings

Everything lives in **Dashboard → Plugins → Lumière**.

| Setting | Options |
|:--|:--|
| **Style** | Studio (clean artwork + logo) or btttr.cc's ready-made posters |
| **Badges** | On / off · Flat, Metallic or Glass · channels · edition · your own badge images |
| **Languages row** | Audio & subtitle languages, optionally only the ones you list (e.g. `en, fr`) |
| **Info line** | Year · genre · rating (IMDb, TMDB, Rotten Tomatoes, Metacritic, Trakt, Letterboxd…) · age rating |
| **Tags** | Trend tags ("Oscar Nominee"…) or a studio / network tag |
| **Language** | 17 languages · Original · Library |
| **Logo** | TMDb's, or **prefer my Jellyfin logo** (pick the right regional logo in Jellyfin) |
| **Poster size** | 1000 × 1500, or 2000 × 3000 for 4K TVs (Studio) |
| **Backdrops** | Off / on · TMDb's best textless backdrop, 4K when there is one, never swapped for a smaller one · soft fade · 1 to 5 per title |
| **Episode thumbnails** | Off / on · clean 1920 × 1080 stills from TMDb · optional title card ("S1 · E3" + episode title, in the library's language) |
| **Pick a poster** | Any TMDb poster for a title, or keep your Jellyfin poster, with live preview |
| **Libraries** | All movie and show libraries, or the ones you pick |
| **Updating** | New titles straight away (on / off) · everything else nightly at 4 AM |
| **Keep as is** | Lock a title or tag it `lumiere-skip` · <kbd>Restore original images</kbd> · pause / resume |
| **Originals** | Keep a copy of each replaced image (on / off) · <kbd>Delete kept originals</kbd> to free the space |
| **TMDb key** | Optional, Jellyfin's own is used when empty |

The settings page also shows how many of your titles have Lumière posters and a live progress card for each run. If a title gets no poster, click **no poster found** to see why.

<br />

## FAQ

<details>
<summary><b>Where do the images come from?</b></summary>
<br />

- **Studio posters:** TMDb's highest-rated poster with no text on it, plus the title's logo from TMDb in your language (or your Jellyfin logo). No textless poster? Seasons use their show's, anything else gets TMDb's official poster with just the badges added.
- **btttr.cc posters:** ready-made from btttr.cc, with the badges added.
- **Backdrops:** TMDb's textless backdrops, biggest first (4K, then 1440p, then 1080p), then the best rated.
- **Episode thumbnails:** TMDb's still for that episode, or the show's backdrop when there is none.
- **Badges:** your files, never a database.

TMDb is used because Jellyfin already uses it for your metadata, it marks which artwork has no text, and it has posters, logos, backdrops and episode stills in one place. Its ratings often come from only a few votes, so if a poster looks off, a better one can be voted up on [TMDb](https://www.themoviedb.org).

</details>

<details>
<summary><b>How do backdrops and episode thumbnails work?</b></summary>
<br />

**Backdrops:** each movie, show and collection gets TMDb's biggest textless backdrop. Your current one is only replaced if TMDb's is bigger, and anything over 4K is scaled to 3840 wide. The optional fade darkens the left and bottom a little so Jellyfin's logo stays readable.

**Episode thumbnails:** TMDb's still is cropped to 1920 × 1080 (4:3 stills fill the frame, no black bars). The title card adds a soft fade, "S1 · E3" in the library's language (French "É", Spanish "T", German "F"…) and the episode's name. They're kept at 1080p since they show as small cards even on a TV.

New titles and episodes get them a few seconds after they arrive; the rest is done nightly. Only what changed is redone.

</details>

<details>
<summary><b>What does "active servers" mean?</b></summary>
<br />

Each Jellyfin server downloads a release once when it updates, so the badge shows the most downloaded release of the last 30 days. It's an estimate from GitHub's download counts: the plugin sends nothing back.

</details>

<details>
<summary><b>A title has no poster</b></summary>
<br />

Click **no poster found** on the status card for the reason. Most often the title is missing an IMDb or TMDb ID, which Jellyfin's normal metadata provides.

</details>

<details>
<summary><b>A badge looks wrong</b></summary>
<br />

Check the title's **Media Info** in Jellyfin, since the badge shows exactly that. After replacing a file, refresh the title's metadata and press <kbd>Update posters now</kbd>.

</details>

<details>
<summary><b>How do I get IMAX, edition or 3D badges?</b></summary>
<br />

They come from the file name, because the video itself doesn't say:

- **IMAX:** `Dune (2021) {edition-IMAX}.mkv` or `Oppenheimer.2023.IMAX.2160p.mkv`
- **Edition:** `{edition-Extended}` shows **EXTENDED EDITION**, or names like `Aliens.1986.Directors.Cut.mkv`
- **3D:** tags like `3D`, `HSBS`, `HOU` or `MVC`, or set it in **Edit metadata**

</details>

<details>
<summary><b>How do I go back to my old posters?</b></summary>
<br />

Lumière keeps a copy of each title's poster (and backdrop or episode thumbnail, if you turn those on) before it replaces it for the first time, including `folder.jpg` / `poster.jpg` you made yourself. Press <kbd>Restore original images</kbd> on the status card to put them all back; Lumière pauses so they stay, and <kbd>Resume</kbd> turns it back on.

Don't need them? Turn off **Keep my original images** and press <kbd>Delete kept originals</kbd> to free the space; images replaced after that can't be put back.

Posters replaced before this feature was added weren't kept. For those, uninstall Lumière and run **Refresh metadata** with **Replace existing images** ticked on each library.

</details>

<details>
<summary><b>How do I change the poster Lumière picked?</b></summary>
<br />

Settings → **Pick a poster**: search the title, click any of TMDb's posters to preview it with your style and badges, then **Use this poster**. A poster with no text gets the logo and info line; one with its title printed on it gets just the badges. For a season, pick the show and choose the season from the list.

To use an image from elsewhere, pick it in Jellyfin first (⋯ → Edit images), then press **Use my Jellyfin poster**: Lumière keeps it and adds the badges. **Back to automatic** undoes either.

</details>

<details>
<summary><b>How do I keep my own poster for some titles?</b></summary>
<br />

To keep it with badges, use **Use my Jellyfin poster** (above). To keep it untouched:

**Lock** the title in Jellyfin (Edit metadata → Lock this item) or give it the tag `lumiere-skip`. A show's tag covers its seasons. Lumière leaves those alone.

</details>

<details>
<summary><b>"Better Posters (Local Quality Fix)" still shows up</b></summary>
<br />

That's this plugin under its old name. Update to the latest Lumière and restart Jellyfin twice, and it removes the old copy by itself.

</details>

<br />

## Credits

**Lumière** is made by [ushereats](https://github.com/ushereats), built on [Better Posters](https://github.com/neurekadev/better-posters) by Neureka. Posters from [btttr.cc](https://btttr.cc), artwork and logos from [TMDb](https://www.themoviedb.org). This product uses the TMDb API but is not endorsed or certified by TMDb.

Licensed under [GPL-3.0](./LICENSE.md).
