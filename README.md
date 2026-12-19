<img src="cbzLab/Assets/logo.png" width="120" alt="cbzLab logo">

# cbzLab

[![build](https://github.com/fexofenadine/cbzLab/actions/workflows/build.yml/badge.svg)](https://github.com/fexofenadine/cbzLab/actions/workflows/build.yml)

**[cbzlab website →](https://fexofenadine.github.io/cbzLab/)** - screenshots, docs and the latest build, all in one place.

**[cbzLite →](https://fexofenadine.github.io/cbzLab/lite/)** - the same editor in your browser, for quick CBZ
edits without installing anything. See [`cbzLite/`](cbzLite/) for what it can and can't do.

A metadata editor for comic book archives. cbzLab opens CBZ and CBR files, lets you
view and edit the `ComicInfo.xml` metadata inside them (single files or whole
batches at once, with undo), and writes changes back safely and quickly - even over a
network share - and saving never alters the page images. You can also pick any page as a
book's cover from a strip of its pages. (The optional Combine Archives and Trim Branding Footers tools do work on
pages, but only ever write a new file and leave the original untouched.) It can also look books up on ComicVine, find and replace across a
library, and rename files from their metadata.

Built with C# / .NET 10 and **Avalonia UI**. Pre-built releases target Windows and
Linux, deployed as a single self-contained executable of about 25 MB - no
installer, no store. (Avalonia itself also runs on macOS, but the project doesn't build or
ship a macOS release - see [Building from source](#documentation) if you want
one.)

> **Note:** an earlier WinUI 3 / Windows-only version of cbzLab lives under
> `cbzLab.winui3/` and is now archived - see
> [`cbzLab.winui3/ARCHIVED.md`](cbzLab.winui3/ARCHIVED.md). All active development
> is in `cbzLab/` (the Avalonia rewrite - it took over the plain `cbzLab` name once
> it reached parity and the WinUI original moved aside).

<p>
  <img src="docs/screenshots/editor-solarized-dark.png" width="49%" alt="cbzLab's editor, Solarized Dark theme">
  <img src="docs/screenshots/gridview-synthwave-dark.png" width="49%" alt="cbzLab's grid view, Synthwave Dark theme">
</p>
<p>
  <img src="docs/screenshots/pagestrip-catppuccin-mocha.png" width="49%" alt="cbzLab's page strip, with page 3 chosen as the cover, Catppuccin Mocha theme">
  <img src="docs/screenshots/batch-github-light.png" width="49%" alt="cbzLab's batch editing, GitHub Light theme">
</p>

More screenshots, across a wider range of the built-in themes, are in the
**[user guide](https://fexofenadine.github.io/cbzLab/guide.html)**.

## Documentation

Also published as a browsable site at **[fexofenadine.github.io/cbzLab](https://fexofenadine.github.io/cbzLab/)**,
rebuilt automatically from these same files whenever they change:

- **[Building from source](https://fexofenadine.github.io/cbzLab/building.html)** -
  environment setup, publishing a distributable executable, and the project layout
  for the current Avalonia app (just the .NET 10 SDK - no Visual Studio or
  platform-specific workload needed), plus a short pointer to building the
  archived WinUI version at the bottom.
- **[User guide](https://fexofenadine.github.io/cbzLab/guide.html)** - opening files,
  the editor, batch editing, grid view, saving, ComicVine lookup, settings and themes.
  The workflow is the same in the Avalonia version; menu/dialog wording matches
  unless noted.
- **Android** - the same editor for phones and tablets; install the `-android-arm64.apk` from the
  releases page (`-android-arm.apk` on an older 32-bit phone, `-android-x64.apk` on an x86 device). The [user guide](https://fexofenadine.github.io/cbzLab/guide.html) has a section on
  how it differs from the desktop app.
- **[Changelog](https://fexofenadine.github.io/cbzLab/changelog.html)** - version
  history for the current Avalonia app, plus the archived WinUI version's history
  below it.

## Quick start

Grab a [published release](../../releases), or build from source:

```powershell
# Windows
dotnet publish cbzLab\cbzLab.csproj -c Release -r win-x64 --self-contained true

# Linux
dotnet publish cbzLab/cbzLab.csproj -c Release -r linux-x64 --self-contained true
```

Then run the published `cbzLab` executable - nothing needs installing.

## License

The code is released under the [MIT License](LICENSE). The cbzLab name, logo and
branding artwork are not covered by it; all rights reserved. The website's fonts
(Audiowide, Outfit, Oooh Baby) are under the SIL Open Font License, with each
licence kept beside its font files in `site/assets/fonts/`. The toolbar icons are
from Microsoft's [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons)
(MIT; licence in `cbzLab.UI/Assets/Icons/`, and built into the app). Other third-party
libraries keep their own licences.

## Code signing policy

**The Windows and Linux executables are not code-signed at present**, so Windows SmartScreen
may warn about the download.

- Release builds come only from the automated GitHub Actions release workflow, built from
  this repository's source.
- Roles: author, reviewer and approver are all [fexofenadine](https://github.com/fexofenadine).
- The Android APKs are signed with the project's own release key.

## Privacy

cbzLab transfers no information to other networked systems unless you ask it to.
ComicVine lookups send your search terms to ComicVine, using your own API key. Update
checks contact GitHub, and only run if you turn on "Check for updates on startup" or choose
Help → Check for Updates. Your files and metadata stay on your computer.
