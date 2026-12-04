<div align="center">

<img src="Assets/Catalog.png" alt="Lumière by ushereats" width="100%" />

**Clean, studio-style posters for your whole Jellyfin library, with quality badges that match the file you actually have.**

[![Release](https://img.shields.io/github/v/release/ushereats/jellyfin-plugin-lumiere?style=flat-square&logo=github&logoColor=F43F5E&label=Release&color=F43F5E)](https://github.com/ushereats/jellyfin-plugin-lumiere/releases/latest)
[![Jellyfin](https://img.shields.io/badge/Jellyfin-12.x-00A4DC?style=flat-square&logo=jellyfin&logoColor=00A4DC)](https://jellyfin.org)
[![License](https://img.shields.io/github/license/ushereats/jellyfin-plugin-lumiere?style=flat-square&label=License&color=14B8A6)](./LICENSE.md)
[![AI](https://img.shields.io/badge/AI-assisted-5786FE?style=flat-square&logo=anthropic&logoColor=5786FE)](https://github.com/ushereats/jellyfin-plugin-lumiere)

<img src="Assets/Posters.jpg" alt="Posters made by the plugin" width="100%" />

</div>

## Why Lumière

Every movie, show, season and collection gets a **studio-style poster**: the title's clean artwork, its official logo over a soft fade, and quality badges along the top. All made automatically, for new titles as soon as they're added.

And the badges are true. Poster plugins like [Better Posters](https://github.com/neurekadev/better-posters) take **4K / HDR** from btttr.cc's database, which goes by what releases exist, not the file you have, so a 1080p file can still show **4K HDR**. Lumière reads the quality from **your own file** (the same data as Jellyfin's **Media Info**) and draws the badges onto the poster itself.

| | Better Posters | Lumière |
|---|---|---|
| Quality badges | btttr.cc's guess from its database | Read from your file |
| Resolution | From the database, can be wrong | 4K, 1440p, 1080p, 720p, SD |
| HDR | From the database | HDR, HDR10+, HLG from your file |
| Dolby | — | Dolby Vision, Atmos, TrueHD, Digital+, Digital |
| DTS | — | DTS:X, DTS-HD MA, DTS |
| Channels and edition | — | Optional: 7.1 / 5.1, Extended Edition / Director's Cut |
| 3D and IMAX | — | From Jellyfin's 3D format and the file name |
| Audio & subtitle languages | — | Optional, only the languages you pick |
| Badge styles | — | Flat, Metallic or Glass |
| Artwork | btttr.cc posters | Clean TMDb artwork + title logo, or btttr.cc |
| Logo language | One language | 17 languages, each title's original, or each library's own |
| Seasons & collections | — | Their own posters |
| Shows in every Jellyfin app | Yes | Yes, badges are part of the image |

<img src="Assets/Badges.jpg" alt="Quality badges" width="100%" />

## Install

1. In Jellyfin, open **Dashboard → Plugins → Repositories** and add:

    ```text
    https://raw.githubusercontent.com/ushereats/jellyfin-plugin-lumiere/main/manifest.json
    ```

2. Open **Catalog**, install **Lumière** and restart Jellyfin.

That's it. New titles get their poster straight away, and the rest of your library is done by a nightly task (4 AM). To do everything now, open the plugin's settings and press **Update posters now**.

> Requires **Jellyfin 12.x**. If you use Better Posters, uninstall it first so the two don't fight over the same posters.

<details>
<summary>Manual install</summary>

1. Download the latest `lumiere_*.zip` from [Releases](https://github.com/ushereats/jellyfin-plugin-lumiere/releases/latest).
2. Stop Jellyfin.
3. Extract it into a `Lumiere` folder inside your Jellyfin `plugins` folder.
4. Start Jellyfin.

</details>

<details>
<summary>Build from source</summary>

With the .NET 10 SDK:

```shell
dotnet publish BetterPosters/BetterPosters.csproj -c Release -o out
```

Copy `BetterPosters.dll` and the `SixLabors.*.dll` files from `out` into a `Lumiere` folder inside your Jellyfin `plugins` folder, then restart Jellyfin.

</details>

## Settings

Everything is under **Dashboard → Plugins → Lumière**:

- **Style:** Studio (clean artwork + logo) or btttr.cc's ready-made posters
- **Badges:** resolution, HDR, Dolby, DTS, 3D and IMAX, in **Flat**, **Metallic** or **Glass** style. Optional: audio **channels** (7.1, 5.1... always, or only when the audio isn't Dolby or DTS) and the **edition** (Extended Edition, Director's Cut...)
- **Your own badge images:** upload a PNG for any badge to use it in place of the built-in one
- **Audio & subtitle languages:** an optional row under the badges. List the languages you care about (e.g. `en, fr`) and the rest show as +N
- **Info line:** year, genre and rating (average, IMDb, TMDB, Rotten Tomatoes, Metacritic, Trakt, Letterboxd or Roger Ebert), age rating
- **Tags:** trend tags ("Oscar Nominee", "Emmy Winner"...) or a studio / network tag
- **Language:** 17 poster languages, **Original** (each title's own language: Korean logo for Parasite, Japanese for anime) or **Library** (each library's preferred download language)
- **Libraries:** all movie and show libraries by default
- **TMDb key:** optional, for studio posters (Jellyfin's own is used when empty)

The settings page shows a **live preview** of one of your movies that updates as you change options (nothing is saved until you press Save), how many of your titles have Lumière posters, and a live progress card for each run. When a run can't find a poster for some titles, click **no poster found** to see which ones and why.

### Where the 3D, IMAX and edition badges come from

- **3D:** Jellyfin's own 3D format, picked up from tags like `3D`, `HSBS`, `HOU` or `MVC` in the file name, or set by hand in **Edit metadata**.
- **IMAX:** "IMAX" in the file, folder or version name, e.g. `Dune (2021) {edition-IMAX}` or `Oppenheimer.2023.IMAX.2160p.mkv`. Jellyfin has no IMAX field and the video itself doesn't say, so the name is the only reliable source.
- **Edition:** Jellyfin's `{edition-...}` tag (`{edition-Extended}` shows **EXTENDED EDITION**), or common names after the year in the file name, like `Aliens.1986.Directors.Cut.mkv`.

## Help

- **A title has no poster:** click **no poster found** on the status card for the reason. Most often the title is missing an IMDb or TMDb ID, which Jellyfin's normal metadata provides.
- **A badge looks wrong:** check the title's **Media Info**, since the badge shows exactly that. After replacing a file, refresh the title's metadata and press **Update posters now**.
- **Going back to the normal posters:** uninstall Lumière, then on each library run **Refresh metadata** with **Replace existing images** ticked.
- **"Better Posters (Local Quality Fix)" still shows in your plugins or image fetchers:** that's the plugin under its old name. Update to the latest Lumière and restart Jellyfin twice, and it removes the old copy by itself.
- **Only the old 1.0.x version shows in the catalog:** remove the repository, add it again, then reinstall.

## Credits

**Lumière** is made by [ushereats](https://github.com/ushereats), built on [Better Posters](https://github.com/neurekadev/better-posters) by Neureka. Posters from [btttr.cc](https://btttr.cc), artwork and logos from [TMDb](https://www.themoviedb.org). This product uses the TMDb API but is not endorsed or certified by TMDb.

Licensed under [GPL-3.0](./LICENSE.md).
