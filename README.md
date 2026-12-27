<img src="cbzLab/Assets/logo.png" width="120" alt="cbzLab logo">

# cbzLab

[![build](https://github.com/fexofenadine/cbzLab/actions/workflows/build.yml/badge.svg)](https://github.com/fexofenadine/cbzLab/actions/workflows/build.yml)

**[cbzlab website →](https://fexofenadine.github.io/cbzLab/)** - screenshots, docs and the latest build, all in one place.

**[cbzLite →](https://fexofenadine.github.io/cbzLab/lite/)** - the same editor in your browser, for quick CBZ
edits without installing anything. See [`cbzLite/`](cbzLite/) for what it can and can't do.

A metadata editor for comic book archives. cbzLab opens CBZ and CBR files, lets you
view and edit the `ComicInfo.xml` metadata inside them (single files or whole
batches at once, with undo), and writes changes back safely and quickly - even over a
network share - and saving never alters the page images.

- **Fill in metadata:** look books up on ComicVine, guess it from file names, number a run in
  sequence, reuse saved templates, and find and replace across a library.
- **Look after a library:** open whole folders and rescan them later, list the books missing
  something, find duplicates, check books for damage, and rename files from their metadata.
- **Work on pages:** choose any page as the cover; or remove and reorder pages, combine archives,
  trim branding footers and convert CBR to CBZ, each into a new file that leaves the original
  untouched.

Built with C# / .NET 10 and **Avalonia UI**. Pre-built releases target Windows and
Linux, as a single self-contained executable of about 25 MB with nothing to install, plus
a `.deb` and an AppImage for Linux, and there is an Android app. (Avalonia itself also runs on macOS, but the project doesn't build or
ship a macOS release - see [Building from source](#documentation) if you want
one.)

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
  (just the .NET 10 SDK - no Visual Studio or platform-specific workload needed).
- **[User guide](https://fexofenadine.github.io/cbzLab/guide.html)** - opening files,
  the editor, batch editing, grid view, saving, ComicVine lookup, settings and themes.
- **Android** - the same editor for phones and tablets; install the `-android-arm64.apk` from the
  releases page (`-android-arm.apk` on an older 32-bit phone, `-android-x64.apk` on an x86 device). The [user guide](https://fexofenadine.github.io/cbzLab/guide.html) has a section on
  how it differs from the desktop app.
- **[Changelog](https://fexofenadine.github.io/cbzLab/changelog.html)** - version
  history, back to the first Windows-only releases.

## Quick start

- **Windows:** run the `.exe` from the [latest release](../../releases/latest).
- **Debian, Ubuntu and Mint:** add the [APT repository](https://fexofenadine.github.io/apt/), and cbzLab
  updates with the rest of your system (from the first release after 3.4.0):

  ```bash
  sudo curl -fsSLo /etc/apt/sources.list.d/fexofenadine.sources https://fexofenadine.github.io/apt/fexofenadine.sources
  sudo apt update && sudo apt install cbzlab
  ```
- **Other Linux:** the `.AppImage` or the plain `linux-x64` program from the release, after `chmod +x`.
- **Android:** the `-android-arm64.apk` from the release.

Or build from source:

```powershell
# Windows
dotnet publish cbzLab\cbzLab.csproj -c Release -r win-x64 --self-contained true

# Linux
dotnet publish cbzLab/cbzLab.csproj -c Release -r linux-x64 --self-contained true
```

Then run the published `cbzLab` executable.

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
may warn about the download. The APT repository's index is signed, so apt checks every package it installs.
- Release builds come only from the automated GitHub Actions release workflow, built from
  this repository's source.
- Roles: author, reviewer and approver are all [fexofenadine](https://github.com/fexofenadine).
- The Android APKs are signed with the project's own release key.

## Privacy

cbzLab transfers no information to other networked systems unless you ask it to.
ComicVine lookups send your search terms to ComicVine, using your own API key. Update
checks contact GitHub, and only run if you turn on "Check for updates on startup" or choose
Help → Check for Updates. Your files and metadata stay on your computer.
