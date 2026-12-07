<div align="center">

<img src="Assets/Catalog.png" alt="Lumière by ushereats" width="100%" />

### Studio-style posters for Jellyfin, with badges that tell the truth.

Clean artwork, the title's own logo, and quality badges read from the file you actually have.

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
> Lumière keeps a copy of every poster it replaces, so you can put your originals back any time with one button. Want to keep a title's own poster? Lock it in Jellyfin or tag it `lumiere-skip`.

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
| **Libraries** | All movie and show libraries, or the ones you pick |
| **TMDb key** | Optional, Jellyfin's own is used when empty |

The settings page also shows how many of your titles have Lumière posters and a live progress card for each run. If a title gets no poster, click **no poster found** to see why.

<br />

## FAQ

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

Posters replaced before this feature was added weren't kept. For those, uninstall Lumière and run **Refresh metadata** with **Replace existing images** ticked on each library.

</details>

<details>
<summary><b>How do I keep my own poster for some titles?</b></summary>
<br />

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
