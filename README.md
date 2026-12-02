<div align="center">

# `>_` QuickCut

**A fast, lightweight audio & video trimmer for Windows with a terminal-style interface.**

Drop a file in, pick the part you want, export. No timeline, no project files, no bloat.

![platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0a0d0a?style=flat-square&labelColor=0a0d0a&color=39ff6a)
![.NET](https://img.shields.io/badge/.NET-8.0-0a0d0a?style=flat-square&labelColor=0a0d0a&color=39ff6a)
![size](https://img.shields.io/badge/binary-~1.4%20MB-0a0d0a?style=flat-square&labelColor=0a0d0a&color=39ff6a)

</div>

---

## Overview

QuickCut is built for one job: cutting a clip out of an audio or video file as quickly as possible.
It opens in under a second, accepts files by drag-and-drop, and exports the selection with a single keystroke.

```
quickcut@local:~$ demo song.mp3█
[ play sel ]  in: 00:04.200 [ set ]  out: 00:11.700 [ set ]  len: 00:07.500   [x] fade-out  mp3 192k  [ export ]
> ok: demo song_0004200-0011700.mp3 (0.17MB) in 0.4s -> Downloads
```

## Features

- **Drag & drop in, drag & drop out**: drop a file onto the window (or onto `QuickCut.exe`), then drag the exported result straight to your Desktop or any folder.
- **Waveform editor**: select a range with the mouse, fine-tune the edges, zoom with the scroll wheel, or type exact timestamps.
- **Instant audio export**: MP3 (128 / 192 / 320 kbps) or lossless WAV, encoded locally in a fraction of a second.
- **Video support**: trim MP4 / WebM / MOV clips, or extract only the audio from a video.
- **Fade in / fade out**: optional 1-second fades on either end.
- **Keyboard-driven**: every common action has a shortcut.
- **Fully offline**: no network access, no telemetry, no installer.
- **Tiny footprint**: a single ~1.4 MB executable that uses the system's built-in WebView2 instead of bundling a browser engine (not Electron).

## Supported formats

| Input | Output |
|---|---|
| MP3, WAV, M4A/AAC, OGG, FLAC, OPUS | MP3, WAV |
| MP4, WebM, MOV, M4V *(codec support depends on WebView2)* | MP4 (H.264/AAC) or WebM, or audio-only MP3/WAV |

## Requirements

- Windows 10 (20H1+) or Windows 11
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (preinstalled on Windows 11)

## Getting started

### Run

1. Download or build `QuickCut.exe`.
2. Launch it and drop a file onto the window, **or** drag a file onto `QuickCut.exe`, **or** right-click a media file → *Open with* → QuickCut.

### Build from source

```powershell
git clone https://github.com/PUTTIPONG-Boss/QuickCut.git
cd QuickCut\src
dotnet publish -c Release -o ..\dist
```

The output is a single file at `dist\QuickCut.exe`.

## Usage

1. **Load**: drop a file into the window.
2. **Select**: drag across the waveform. Drag either edge to adjust, or type values into `in:` / `out:`.
3. **Preview**: press <kbd>Space</kbd> to play the selection.
4. **Export**: choose a format and press <kbd>Ctrl</kbd>+<kbd>S</kbd>. The file is saved to *Downloads*; drag the output chip to save it elsewhere.

Exported files are named after the source and the selected range, for example `song_0004200-0011700.mp3`.

### Keyboard shortcuts

| Key | Action |
|---|---|
| <kbd>Space</kbd> | Play / stop the selection |
| <kbd>Shift</kbd>+<kbd>Space</kbd> | Play from the cursor |
| <kbd>I</kbd> / <kbd>O</kbd> | Set in / out point at the cursor |
| <kbd>←</kbd> / <kbd>→</kbd> | Seek ±1 s (<kbd>Shift</kbd>: ±0.1 s) |
| <kbd>Z</kbd> | Zoom to selection |
| <kbd>0</kbd> | Zoom to fit |
| Mouse wheel | Zoom (with <kbd>Shift</kbd>: pan) |
| <kbd>Ctrl</kbd>+<kbd>S</kbd> / <kbd>Enter</kbd> | Export |

## How it works

```
┌──────────────── QuickCut.exe (.NET 8 WinForms) ────────────────┐
│  • dark-themed native window, command-line / "Open with" args  │
│  • extracts embedded UI to %LOCALAPPDATA%\QuickCut\web         │
│                                                                │
│   ┌──────────────── WebView2 (system Chromium) ─────────────┐  │
│   │  web/index.html   UI, waveform, selection, playback     │  │
│   │  Web Audio API    decode, slice, fade, WAV encode       │  │
│   │  lame.min.js      MP3 encode (offline)                  │  │
│   │  MediaRecorder    video clip capture                    │  │
│   └─────────────────────────────────────────────────────────┘  │
└────────────────────────────────────────────────────────────────┘
```

## Project structure

```
QuickCut/
├── src/
│   ├── Program.cs          # Window host, WebView2 setup, file-open handling
│   ├── QuickCut.csproj     # Single-file publish configuration
│   ├── quickcut.ico
│   └── web/
│       ├── index.html      # The entire editor UI and logic
│       └── lame.min.js     # MP3 encoder
└── README.md
```

## Known limitations

- **Video export runs in real time.** A 30-second clip takes about 30 seconds and is re-encoded. Audio export is near-instant.
- **Audio is resampled to 48 kHz** on load, the highest rate the MP3 encoder supports.
- **Very long files** (hours) are decoded fully into memory and may use significant RAM.

## Roadmap

- [ ] Lossless, instant video trimming via optional FFmpeg integration
- [ ] Multiple selections / batch export
- [ ] Remember last export folder

## Acknowledgements

- [lamejs](https://github.com/zhuker/lamejs) for MP3 encoding (LGPL-3.0)
- [Microsoft Edge WebView2](https://developer.microsoft.com/microsoft-edge/webview2/)
