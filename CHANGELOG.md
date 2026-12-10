# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.2.2] - 2026-12-10

### Added
- Integrated poster optimization: Lumière saves generated and downloaded posters as JPEG, caps width (default 900 px) without upscaling, and exposes quality settings.
- SHA-256 tracking of final saved poster files in `applied.json`; externally replaced posters are regenerated on the next regular run. Legacy signature-only entries migrate automatically.
- When neither TMDb nor btttr.cc has a poster, use the existing Jellyfin poster as the source for quality badges and optimization; use the saved pre-Lumière original on later runs to prevent stacking badges.

## [1.1.84] - 2026-12-09

### Added
- **Pick a poster** (new section in the settings): search any movie, show, season or collection, see every poster TMDb has for it, preview it with your style and badges, and keep it. It goes on straight away and stays through every run. **Use my Jellyfin poster** keeps a poster you picked in Jellyfin (⋯ → Edit images) with the badges on top, and **Back to automatic** undoes it. Titles with a picked poster are listed in the section.

### Changed
- **Episode thumbnails are much faster on a first run:** one TMDb call per season instead of one per episode.
- **Safer image handling:** Lumière now only decodes JPEG, PNG and WebP (anything else is refused before it's read), never parses image metadata (ICC / EXIF), and refuses images over 100 megapixels. This shuts out the known ImageSharp issues, which are in TIFF, GIF, EXR and ICC handling. ImageSharp stays on 3.1.11 because 3.2 needs a paid license key to build.
- Saved state (what each title got, picked posters) is written the same safe way everywhere: batched a few seconds after changes, swapped in whole so a crash never leaves half a file, and flushed when Jellyfin shuts down.
- Code cleanup: the three biggest files are split by job, with no change to how posters look (all 110 preview renders are pixel-identical to the previous release).

## [1.1.79] - 2026-12-09

### Added
- **Keep my original images** (Updating section, on by default): turn it off to stop Lumière keeping a copy of each image it replaces and save disk space. Restore can't put back images replaced while it's off. Thanks @maestronix for #14!
- **Delete kept originals** on the status card: shows how many originals are kept and how much space they take, and deletes them all in one go without touching your current images. Turning the setting off offers to delete the ones already kept.

## [1.1.77] - 2026-12-07

### Added
- **Backdrops** (new Backdrops & episodes section, off by default): TMDb's best backdrop with no text on it, in 4K when there is one, for movies, shows and collections. A backdrop is only ever replaced by a bigger one. Optional soft fade on the left and bottom so Jellyfin's logo and details stay readable, and 1 to 5 backdrops per title. Thanks @mathieuletyrant for #11!
- **Episode thumbnails** (off by default): a clean 1920 × 1080 still from TMDb for every episode in place of a random frame, the show's backdrop when TMDb has no still. Optional title card: "S1 · E3" and the episode's title, with the library language's letters (French "É", Spanish "T"...). Thanks @mathieuletyrant for #12!
- Both keep the images they replace: **Restore original images** puts backdrops and episode thumbnails back too, and locked or `lumiere-skip` titles are left alone.

## [1.1.75] - 2026-12-07

### Added
- **Prefer my Jellyfin logo** (Look): uses the logo picked for a title in Jellyfin (Edit images → Logo) before TMDb's. TMDb can't tell regional logos apart (France / Québec, Spain / Latin America), so this lets you pick the right one. Thanks @kampirrin22 and @Nihimia for #10!
- **Large posters (2000 × 3000)** (Look, Studio style): sharper posters for 4K TVs. Suggested by @mathieuletyrant in #11.

## [1.1.73] - 2026-12-06

### Changed
- **Shade on bright posters** now looks like a streaming app: a soft fade from the top edge, darkest at the very top and gone just under the badges, across the whole width. No more dark blob behind the badges. It still only appears on bright tops, as strong as needed.

## [1.1.71] - 2026-12-05

### Fixed
- The settings page showed "Lumière is paused" even when it wasn't (nothing was actually paused; the banner just didn't hide).

## [1.1.70] - 2026-12-05

Fixes and features from your feedback on Reddit and GitHub. Thanks everyone who reported things!

### Added
- **Your original posters are kept**: before Lumière replaces a title's poster for the first time, it keeps a copy of the one it had (including folder.jpg / poster.jpg you made yourself). **Restore original posters** on the status card puts them all back and pauses Lumière so they stay; **Resume** turns it back on. Posters replaced before this version can't be restored this way.
- **Leave titles alone**: Lumière skips titles you've **locked** in Jellyfin (Edit metadata → Lock this item) and titles tagged **lumiere-skip** (a show's tag covers its seasons).
- **Shade on bright posters** (Badges, off by default): a soft dark shade behind the badges when the poster is bright there, so they stay readable on white or light artwork.
- **Titles with no TMDb or IMDb id** (e.g. anime with AniDB / AniList metadata) are found on TMDb by their name and year in Studio style.

### Fixed
- **Movies with several versions** (e.g. a 4K and a 1080p file): every version now gets the poster (no more blank entries), and the badges show the best version.
- **Collections** (and any title TMDb has no logo for) use the logo the title already has in Jellyfin, so collection posters get their logo instead of the name in text.

## [1.1.65] - 2026-12-04

### Added
- **Match my images to the badge style**: a switch under Your own badge images that draws uploaded logos as white marks (chrome with Metallic), so colour logos match the built-in badges. Logos on a transparent background keep their exact shape; logos on a solid background use their light or dark parts. Off by default, and your images are never changed.

## [1.1.62] - 2026-12-04

### Added
- **Your own badge images**: under Badges, upload a PNG for any badge (each resolution, HDR / HDR10+ / HLG, Dolby Vision, Atmos, TrueHD, Digital+, Digital, DTS:X, DTS-HD MA, DTS, IMAX, 3D) and it's used in place of the built-in one. Transparent margins are trimmed so everything lines up, and replacing an image redoes only the posters that use it. Empty slots keep the built-in badges.

## [1.1.60] - 2026-12-04

### Changed
- **DTS badge** now has two lines like the Dolby mark (DTS:X / IMMERSIVE, DTS-HD / MASTER AUDIO, DTS / SURROUND), so the two sit evenly side by side. It turns on and off with **Quality badges**, like Dolby audio (no separate switch). Suggested by @razorlikes in #8.
- **Channels** is a dropdown: Off, **When not Dolby or DTS** (shows it for FLAC, AAC, Opus... and keeps Atmos and DTS posters clean) or Always. Suggested by @razorlikes in #8.

## [1.1.58] - 2026-12-04

### Fixed
- **Channels** now show for every audio format (FLAC, Opus, AAC, PCM...), not only next to a Dolby or DTS badge. Thanks @razorlikes for #8!

## [1.1.57] - 2026-12-04

### Added
- **DTS badge**: DTS:X, DTS-HD MA or DTS when that's the best audio track. The best track wins: Atmos, then DTS:X, DTS-HD MA, TrueHD, DTS, Dolby Digital Plus, Dolby Digital. On by default, with its own switch. Requested by @razorlikes in #7, thank you!
- **Channels**: 7.1, 5.1, 2.0... next to the audio badge, from the best audio track. Off by default.
- **Edition**: "Extended Edition", "Director's Cut", "Final Cut"... under the badges, from Jellyfin's `{edition-...}` tag or the file name. Off by default.

### Changed
- Dolby audio is named properly: **TrueHD**, **Digital+** (Dolby Digital Plus) and **Digital** (Dolby Digital) instead of "Digital" for all three. Posters with those tracks are redone on the next run.

## [1.1.55] - 2026-12-04

### Added
- **IMAX badge**: IMAX versions get an IMAX mark next to the HDR / resolution badges, in all three badge styles. It comes from "IMAX" in the file, folder or version name (e.g. `Dune (2021) {edition-IMAX}`), since Jellyfin has no IMAX field. Requested by @kushal10 in #7, thank you!

## [1.1.53] - 2026-12-04

A big one: language badges, two new logo language options, and every open GitHub issue sorted. Thanks to everyone who reported things and asked for features, on GitHub and Reddit.

### Added
- **Audio & subtitle languages**: an optional row under the badges with the audio languages (speaker) and subtitle languages (CC), read from your files. Turn on **Audio & subtitle languages** under Badges. To show only the languages you care about, type them in **Only these languages** (e.g. `en, fr`) and the rest show as +N. Follows the badge style.
- **Original logo language**: a new **Original** choice under Language. Each title gets the logo in its own language (Korean for Parasite, Japanese for anime), English when there's none.
- **Library language**: a new **Library** choice under Language uses each library's own preferred download language, for servers with libraries in different languages. Requested by @razorlikes in #3, thank you!
- **Why no poster**: "no poster found" on the status card now opens the list of those titles with the reason for each (no TMDb/IMDb id in Jellyfin's metadata, no artwork on TMDb, btttr.cc has none...), and every miss is logged too. Requested by @mathieuletyrant in #6, thanks for the detailed write-up!

### Fixed
- **Badges in the wrong place** (btttr.cc style): badges could land a third of the way down a poster, or sit on top of the trend tag ("À Binger" on This Is Us). btttr.cc sometimes crops the tagged and untagged posters differently, which threw off how the tag was found. It's now found from its shape, so the badges always sit just under it, or at the top when there's none. Reported by @mathieuletyrant in #4 and #5, thank you!
- **Hiding the banners** (#5): in Studio style they're gone since 1.1.49. In the btttr.cc style, turn off **Trend tags** under Style (btttr.cc only offers all on or all off).

## [1.1.49] - 2026-12-04

### Fixed
- Studio style: titles without clean artwork fall back to a btttr.cc poster, and that poster still had btttr.cc's trend tag ("#8 Today"...) even though the trend tag switch is hidden in Studio. The fallback is never tagged now, and those posters are redone on the next run.

## [1.1.48] - 2026-12-04

### Added
- **3D badge**: 3D movies get a 3D chip next to the resolution. It uses Jellyfin's own 3D format (from tags like 3D, HSBS, HOU or MVC in the file name, or set by hand in Edit metadata).
- **Badge style** setting: Flat (the original look, still the default), Metallic (chrome Dolby and HDR, raised gold chip) and Glass (the badges on a frosted glass plate). The live preview shows it.

### Fixed
- Servers that had the plugin from before the rename ("Better Posters (Local Quality Fix)") kept switching between the old and new version on every restart. The leftover old copy is now removed by itself after one restart.

## [1.1.45] - 2026-12-04

### Added
- **Live preview** on the settings page: one of your movies made with the settings as they are on the page, updated as you change them (nothing is saved until you press Save). "Try another movie" shows a different one.
- **Always-on coverage** on the status card: how many of your titles have Lumière posters, e.g. "1,240 of 1,312".

### Fixed
- The status card no longer runs off the side of the screen on phones.

## [1.1.43] - 2026-12-04

### Changed
- **New name: Lumière** (by ushereats). Your settings, scheduled task and posters carry over; libraries that had the old name ticked as an image fetcher keep working.
- New logo and plugin card.

## [1.1.40] - 2026-12-04

### Changed
- Cleaner release notes and plugin catalog history (each version now lists only its own changes). No change to how posters are made.

## [1.1.37] - 2026-11-07

### Fixed
- New titles wait for their IMDb ID and the file's quality before the poster goes on (it could go on without badges, or be skipped when only the TMDb ID had arrived), and are tried again later when no poster can be made yet.

## [1.1.35] - 2026-11-01

### Changed
- New titles get their poster a few seconds after Jellyfin has their details (was a fixed 20-second wait that could miss titles still being filled in; those are now checked again every few seconds for up to 5 minutes).

## [1.1.33] - 2026-11-01

### Fixed
- Settings page on phones: the switches stay on the right.

## [1.1.32] - 2026-11-01

### Added
- **Season and collection posters** (studio style): each season gets its own TMDb artwork (or the show's) with the show's logo and "Season 2" in the info line; collections get their TMDb collection artwork with the name and the number of films. Quality badges come from the season's episodes / the collection's best film.
- **Live progress** on the settings page: how far a run is, which title it's on, time left, and how many posters were made, already up to date, not found or failed.
- **New settings page**: a status card with the Update / Replace buttons at the top, the style picked from cards, sections (Look, Badges, Updating, Advanced) you can jump between, only the options for the chosen style, and a save bar that shows up when something changed.

### Changed
- Artwork downloaded from TMDb is kept on the server, so rebuilding posters after a settings change downloads nothing again (unused files are cleared after 120 days, and the cache never grows past 4 GB).
- TMDb's limits are respected: a few requests at a time, spaced out, and retried with growing waits when TMDb is busy or briefly down, so big libraries no longer end up with gaps.

## [1.1.29] - 2026-11-01

### Changed
- The 4K / 1440p / 1080p / 720p chip is now a copy of btttr.cc's: frosted light glass with the poster faintly behind it, the letters cut out of it (the poster shows through them, darkened), an Arial-style heavy bold (Arimo, built in), btttr.cc's size, corners and position.
- Studio style: titles with no clean artwork on TMDb now get TMDb's full-size official poster (with just the badges added) instead of btttr.cc's 500 px one, so they're sharp too.
- Updating is about 3x faster: three titles at a time.

## [1.1.25] - 2026-11-01

### Changed
- Sharper posters: studio posters are made from TMDb's full-size artwork and logos at 1000 x 1500 (was 780 x 1170), with better resizing, and every poster is saved at higher JPEG quality with full colour detail.
- The tag at the top of studio posters is off by default (setting "Tag at the top").

## [1.1.23] - 2026-11-01

### Added
- Studio posters look closer to SpatialPosters: a tag hanging from the top edge (the studio or network, e.g. "Adult Swim", or the genre; setting "Tag at the top"), coloured from the poster itself, with the quality badges under it; bigger title logos; a soft grey info line.

## [1.1.21] - 2026-11-01

### Added
- **Studio posters** (the new default style): each title's clean artwork from TMDb (no text printed on it), its logo placed at the bottom over a soft fade, an info line underneath (rating, year, genre, age rating) and your real quality badges at the top. Titles TMDb has no clean artwork for get the btttr.cc poster as before. Switch back to btttr.cc's posters under Poster Style.
- Settings for the studio style: title logo on/off (off = the title in text), how dark the fade is, year on/off, and an optional TMDb key (empty = the one Jellyfin's TMDb plugin uses). Genre, Ratings, Age Rating and Language apply to both styles.

### Changed
- The 4K / 1440p / 1080p / 720p chip now matches btttr.cc's own quality badge: its size, padding and corners, and near-black letters cut out of the chip.

## [1.1.15] - 2026-11-01

### Fixed
- Installing from the plugin repository works: the old manifest pointed at a release that no longer existed, and a second, broken release workflow ran on every tag. One workflow now builds, tests on a real Jellyfin 12, releases and writes the manifest (with the right checksum) automatically.
- The settings page saved to the *original* Better Posters plugin's settings instead of this one's, so "Quality badges" never turned on. It now saves to this plugin.
- "Update Better Posters" skipped every library unless "Better Posters (Local Quality Fix)" had been ticked as an image fetcher in each library, so posters were never replaced. It now covers every movie and show library (switchable).
- The update task never drew the quality badges (it saved btttr.cc's plain poster). It now draws them.
- Badges no longer depend on fonts being installed on the server (the font is built in).

### Changed
- New badge look matching the Ushereats theme: Dolby logo with ATMOS / VISION, HDR / HDR10+ / HLG, and a light 4K / 1440p / 1080p / 720p chip, centred at the top with a soft shadow. With trend tags on ("Oscar Nominee"...), the badges sit just under the tag instead of over it.
- Dolby Atmos and Dolby Digital are detected from the audio tracks.
- Shows use the best of their newest episodes.
- New titles (and upgraded files) get their poster within a minute; the task runs nightly and only re-downloads titles that changed.
- Settings: "Update posters now" and "Replace every poster now" buttons.

## [1.0.5] - 2026-08-25

### Changed
- Move Better Posters updates to the official GitHub project; replace the old Jellyfin update source and reinstall the plugin to keep receiving releases.

## [1.0.4] - 2026-07-10

### Changed
- Moved the plugin repository to a new home. Reinstall Better Posters with the updated repository URL to keep receiving updates.

## [1.0.3] - 2026-06-16

### Added
- Add catalog and preview artwork for plugin listings.

### Fixed
- Prevent Update Better Posters from replacing posters in libraries where Better Posters is disabled.

## [1.0.2] - 2026-06-15

### Fixed
- Fix Update Better Posters so manual task runs replace existing movie and show posters.

## [1.0.1] - 2026-06-15

### Changed
- Move automatic poster update scheduling to Jellyfin Scheduled Tasks.

### Fixed
- Stop Update Better Posters from being scheduled daily by default.
- Clarify rating labels in plugin settings.

## [1.0.0] - 2026-06-15

### Added
- Add Better Posters as a Jellyfin image provider for movie and show posters from btttr.cc.

[Unreleased]: https://github.com/neurekadev/better-posters/compare/1.0.5...HEAD
[1.0.5]: https://github.com/neurekadev/better-posters/compare/1.0.4...1.0.5
[1.0.4]: https://github.com/neurekadev/better-posters/compare/1.0.3...1.0.4
[1.0.3]: https://github.com/neurekadev/better-posters/compare/1.0.2...1.0.3
[1.0.2]: https://github.com/neurekadev/better-posters/compare/1.0.1...1.0.2
[1.0.1]: https://github.com/neurekadev/better-posters/compare/1.0.0...1.0.1
[1.0.0]: https://github.com/neurekadev/better-posters/tree/1.0.0
