# DiscPlayer: Blu-ray & DVD player for Windows

A Windows desktop app (single `DiscPlayer.exe`, 64-bit) for watching Blu-ray and DVD discs, with a
QTGMC-style deinterlacer that avoids the up/down "bouncing" of basic bob deinterlacing.

![DiscPlayer window playing a Blu-ray](docs/images/app-window.png)

*Mock-up of the DiscPlayer window, drawn to match the app's layout. It is not a screenshot of real playback.*

## Download

**[⬇ Download DiscPlayer.exe](https://github.com/johndavey5/DiscPlayer-for-Windows/releases/latest/download/DiscPlayer.exe)**
or the [ZIP](https://github.com/johndavey5/DiscPlayer-for-Windows/releases/latest/download/DiscPlayer-win-x64.zip).
Every version is on the [Releases page](https://github.com/johndavey5/DiscPlayer-for-Windows/releases).

**To install:** download `DiscPlayer.exe` and save it anywhere, for example in a `DiscPlayer` folder
inside Documents. Double-click it to start. If Windows SmartScreen says "Windows protected your PC",
click **More info → Run anyway**; this appears because the exe isn't code-signed. To add a Start-menu
entry, right-click the exe and choose **Pin to Start**.

Requirements: Windows 10 or 11 (64-bit). Nothing else to install: the .NET runtime and the playback
engine are built into the exe.

## Features

- **Detects drives automatically.** Lists every internal and **external USB** Blu-ray/DVD drive. It
  updates as soon as a drive is plugged in or a disc is inserted (it listens for `WM_DEVICECHANGE` and
  also checks every 3 seconds). It can start playing a newly inserted disc automatically.
- **Recognises the disc type.** A disc with `BDMV` is played as a Blu-ray (`bluray://`). A disc with
  `VIDEO_TS` is played as a DVD (`dvd://`). For a data disc you pick a video file from it.
- **Plays ordinary video files:** MP4, MKV, AVI, MOV, WMV, WebM, FLV, MPG, TS/M2TS, 3GP, OGV and
  more, using the same engine as the mpv player. Use **📂 Open ▾ → Video file(s)…** (Ctrl+O). Pick
  several files, or a whole folder, to play them in order as a playlist; press N and P for the next
  and previous file. You can also drag files onto the window, or right-click a video in Explorer and
  choose **Open with → DiscPlayer**.
- **Subtitles for files:** a `.srt`/`.ass` file with the same name as the video loads automatically.
  To load one yourself, use **Subtitles → Load subtitle file…**.
- **Smart deinterlacing for files:** normal (progressive) videos such as phone, camera and download
  MP4s play untouched, with no smoothing and no frame doubling. If a file is interlaced (TV
  recordings, camcorder `.mts`, `.vob` rips), the deinterlacer switches on by itself when the first
  interlaced frame appears.
- It also opens **ISO images**, **BDMV folders** and **VIDEO_TS folders** from the same Open menu.
- **Title selector:** it starts on the longest title (the main movie). There are also chapter skip,
  audio track and subtitle menus, a seek bar, volume, fullscreen and eject.
- **Deinterlacing modes** (choose from the toolbar; press `D` to cycle through them):

| Mode | What it does |
|---|---|
| **QTGMC-style** *(default)* | `bwdif` at field rate (50/60 fps, motion adaptive, rebuilds the missing lines) followed by a temporal-only `hqdn3d` that removes line twitter and shimmer. |
| Edge-directed | `estdif` (edge slope tracing) at field rate, plus the same anti-shimmer pass. |
| bwdif 2x | Plain field-rate bwdif. |
| Real QTGMC | Runs the actual QTGMC (QTempGaussMC) through VapourSynth. Install it with one click from the ⚙ menu (see below). |
| Off | For progressive / film discs. |

  The ⚙ menu has a field-order setting (Auto/TFF/BFF), "force deinterlace" for discs that are flagged
  wrongly, **Real QTGMC: Install all**, aspect ratio and the auto-play option.

### Why the picture doesn't bounce

A simple "bob" shows the top field and then the bottom field, each one line-doubled. That makes the
whole picture jump up and down by half a line 50–60 times a second. Like QTGMC, DiscPlayer instead
rebuilds every missing line from the neighbouring lines and from the previous and next fields. It uses
the correct field order, so each output frame is a full frame in the right position. A temporal
stabilising pass then removes the remaining flicker on fine detail.

## How it works

![How DiscPlayer works: find drives, identify the disc, read and decode, deinterlace, show it](docs/images/how-it-works.png)

1. **Find drives.** When the app starts, it asks Windows for every optical drive. Internal SATA
   drives and external USB drives both appear. Windows sends the app a device-change message when a
   drive is plugged in or a disc goes in, and the app also checks every 3 seconds as a backup. The
   drive list then updates without a restart. (`src/DiscDetector.cs`, `src/MainForm.cs`)
2. **Identify the disc.** A disc with a `BDMV` folder is a Blu-ray. A disc with a `VIDEO_TS` folder
   is a DVD. For ISO images the app looks for those folder names inside the image.
3. **Read and decode.** The disc is handed to libmpv, the engine behind the mpv player.
   libbluray and libdvdnav read the disc structure, and the longest title (the main film) starts
   first. FFmpeg decodes the video, using the graphics card where possible.
   (`src/Mpv.cs`)
4. **Deinterlace.** DVDs and 1080i Blu-rays store interlaced video. DiscPlayer runs its QTGMC-style
   filter chain on every interlaced frame (`src/Deinterlace.cs`), as shown below.
5. **Show it.** mpv's GPU renderer draws the video into the DiscPlayer window and matches the frame
   rate to your screen, so 50/60 fps output plays smoothly.

### Deinterlacing without bouncing

![Simple bob makes the picture jump half a line; DiscPlayer's QTGMC-style mode keeps it steady](docs/images/deinterlacing.png)

## Using the app

1. Connect your USB Blu-ray/DVD drive, if you have one, and start `DiscPlayer.exe`. To watch a
   video file instead, press **📂 Open ▾ → Video file(s)…** or drag the file onto the window.
2. Insert a disc. The drive box shows its type, for example `F:  Blu-ray – MY_FILM`. With
   auto-play on (the default), it starts by itself. Otherwise press **▶ Play Disc**.
3. Choose a different title from the **Title** box. Use **Audio** and **Subtitles** to change
   language.
4. **Deinterlace** is set to *QTGMC-style* by default. If a film disc looks soft, choose **Off**. If
   you still see combing lines, open **⚙** and turn on *Force deinterlace*.
5. Double-click the picture or press **F** for fullscreen.

## Keyboard and mouse

| Key | Action |
|---|---|
| Space / right-click | Play or pause |
| F / Enter / double-click | Fullscreen (Esc to leave it) |
| Ctrl+O | Open video files |
| N / P | Next / previous file |
| ← → | Seek 10 seconds |
| ↑ ↓ / mouse wheel | Volume |
| PgUp / PgDn | Previous / next chapter |
| A / S | Next audio / subtitle track |
| D | Next deinterlace mode |
| M | Mute |

## Important limitations

- **Encrypted commercial Blu-rays:** Most shop-bought Blu-rays are AACS or BD+ encrypted.
  DiscPlayer includes **no** decryption keys or decryption libraries. You supply them yourself in
  the Keys folder (see the next section).
- **Disc menus:** The playback engine (libmpv) plays titles directly. Interactive DVD and Blu-ray menus
  are not shown, so use the **Title** box instead.
- **Real QTGMC is slow.** It is CPU-heavy, which is fine for DVDs. On 1080i Blu-rays it needs a fast
  CPU to keep up; if playback stutters, switch back to QTGMC-style mode.

## Real QTGMC: one-click install

Open **⚙ → Real QTGMC: Install all…** and press **Install all**. A window shows a progress bar and
a log while DiscPlayer does the following:

1. It installs the Microsoft Visual C++ runtime, but only if Windows doesn't have it yet. Windows
   asks you to approve this step.
2. It downloads a private copy of **Python 3.13**, from the official `python` package on NuGet.
3. It uses pip to install **VapourSynth** and **QTGMC** (`QTempGaussMC` from
   [vsjetpack](https://pypi.org/project/vsjetpack/)). It also installs the plugins QTGMC uses:
   mvtools/mvutensils, znedi3, zsmooth, resize2, bwdif, fmtconv, akarin and vszip. Only ready-made
   Windows packages are used, so nothing has to be compiled.
4. It test-runs QTGMC on a small blank test clip.
5. It switches the Deinterlace box to **Real QTGMC**.

The download is about 130 MB and uses about 400 MB of disk space. Everything goes into
`%LOCALAPPDATA%\DiscPlayer\QTGMC`, so no other Python or VapourSynth on your PC is touched. The
same window has **Reinstall / update all** and **Remove** buttons. If you choose Real QTGMC in the
Deinterlace box before it's installed, DiscPlayer offers to install it.

## Keys folder (for encrypted Blu-rays)

![The Keys window shows which decryption files are present and which are missing](docs/images/keys-window.png)

*Mock-up of the Keys window.*

When DiscPlayer starts, it creates a **`Keys`** folder next to `DiscPlayer.exe`. If that location
can't be written to, for example inside Program Files, the folder goes in
`%APPDATA%\DiscPlayer\Keys` instead. Put your own files in it:

| File | Needed for |
|---|---|
| `libaacs.dll` (64-bit) | AACS-encrypted Blu-rays |
| `KEYDB.cfg` | AACS-encrypted Blu-rays (the key database) |
| `libbdplus.dll` (64-bit) | Optional, only for BD+ discs |
| `bdplus\` folder | Optional, only for BD+ discs |

How DiscPlayer handles the folder:

- **The 🔑 button in the toolbar shows the status.** It is green (**🔑 Keys ✓**) when `libaacs.dll`
  and `KEYDB.cfg` are both present, and amber (**🔑 No keys**) when the folder is empty or missing
  one of them.
- **Clicking the button opens the Keys window.** It shows the folder path, lists each file as found
  or missing, and gives the number of disc entries in `KEYDB.cfg` and the date it was last updated.
  It also has **Open Keys folder** and **Check again** buttons.
- **The folder is watched while the app runs.** Adding, replacing or deleting a file updates the
  status straight away, with no restart.
- **The app sets up libbluray to use your files.** It points libbluray at `libaacs.dll` and
  `libbdplus.dll` in the folder. It also copies `KEYDB.cfg` to `%APPDATA%\aacs\` and the `bdplus\`
  data to `%APPDATA%\bdplus\`, which is where those libraries look. A file is copied only when the
  Keys-folder copy is newer.
- **Messages say when keys are missing.** When a Blu-ray is inserted and the keys are missing, the
  status bar says so. If a Blu-ray fails to play, the error message says which key files are missing.

DVDs, unencrypted Blu-rays, ISO images and BDMV folders play without anything in this folder. Only
use keys that you are legally allowed to use where you live.

## Building

### Automatic builds (GitHub Actions)

Every push to `main` runs `.github/workflows/build.yml` on a Windows machine. It downloads libmpv,
builds a single self-contained `DiscPlayer.exe`, and publishes it as a new
[Release](https://github.com/johndavey5/DiscPlayer-for-Windows/releases). This takes about 3 minutes.

### Keys folder (for encrypted Blu-rays)

![The Keys window shows which decryption files are present and which are missing](docs/images/keys-window.png)

*Mock-up of the Keys window.*

When DiscPlayer starts, it creates a **`Keys`** folder next to `DiscPlayer.exe`. If that location
can't be written to, for example inside Program Files, the folder goes in
`%APPDATA%\DiscPlayer\Keys` instead. Put your own files in it:

| File | Needed for |
|---|---|
| `libaacs.dll` (64-bit) | AACS-encrypted Blu-rays |
| `KEYDB.cfg` | AACS-encrypted Blu-rays (the key database) |
| `libbdplus.dll` (64-bit) | Optional, only for BD+ discs |
| `bdplus\` folder | Optional, only for BD+ discs |

How DiscPlayer handles the folder:

- **The 🔑 button in the toolbar shows the status.** It is green (**🔑 Keys ✓**) when `libaacs.dll`
  and `KEYDB.cfg` are both present, and amber (**🔑 No keys**) when the folder is empty or missing
  one of them.
- **Clicking the button opens the Keys window.** It shows the folder path, lists each file as found
  or missing, and gives the number of disc entries in `KEYDB.cfg` and the date it was last updated.
  It also has **Open Keys folder** and **Check again** buttons.
- **The folder is watched while the app runs.** Adding, replacing or deleting a file updates the
  status straight away, with no restart.
- **The app sets up libbluray to use your files.** It points libbluray at `libaacs.dll` and
  `libbdplus.dll` in the folder. It also copies `KEYDB.cfg` to `%APPDATA%\aacs\` and the `bdplus\`
  data to `%APPDATA%\bdplus\`, which is where those libraries look. A file is copied only when the
  Keys-folder copy is newer.
- **Messages say when keys are missing.** When a Blu-ray is inserted and the keys are missing, the
  status bar says so. If a Blu-ray fails to play, the error message says which key files are missing.

DVDs, unencrypted Blu-rays, ISO images and BDMV folders play without anything in this folder. Only
use keys that you are legally allowed to use where you live.

## Building locally on Windows

```powershell
winget install Microsoft.DotNet.SDK.8
winget install 7zip.7zip
.\build.ps1          # -> out\DiscPlayer.exe
```

## Licence / credits

The playback engine is [mpv](https://mpv.io) (libmpv), with FFmpeg, libbluray and libdvdnav. The
Windows build comes from [shinchiro/mpv-winbuild-cmake](https://github.com/shinchiro/mpv-winbuild-cmake).
libmpv in that build is GPL-licensed, so DiscPlayer releases are distributed under GPL-3.0.
