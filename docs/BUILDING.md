<img src="../cbzLab/Assets/logo.png" width="120" alt="cbzLab logo">

# Building cbzLab from source

cbzLab is a plain SDK-style .NET 10 project - no platform-specific workload,
no Windows-only tooling. If you have the .NET 10 SDK or newer, you can build and run it, on Windows or Linux.

## Prerequisites

Just the **.NET 10 SDK** - <https://dotnet.microsoft.com/download/dotnet/10.0>.
Confirm it's installed with:

```powershell
dotnet --list-sdks
```

You want a `10.0.x` entry or later; `global.json` accepts either. Any editor works: Visual Studio 2026, VS Code (with
the C# Dev Kit extension), JetBrains Rider, or a plain text editor plus the
`dotnet` CLI - none of it is required, just convenient.

## Building and running

```powershell
git clone https://github.com/fexofenadine/cbzLab.git
cd cbzLab
dotnet build cbzLab.sln
dotnet run --project cbzLab/cbzLab.csproj
```

NuGet packages restore automatically on first build.

## Running the tests

```powershell
dotnet test cbzLab.Tests/cbzLab.Tests.csproj
```

About 460 xUnit tests cover the services and view models: archives, ComicInfo
XML, validation, settings, undo, Find & Replace, file-name patterns, the
updater's asset choice and hash check, and more. Tests that need real settings
get a throwaway config folder of their own (`TestConfig`), so they never touch
your actual `%APPDATA%\cbzLab` (`~/.config/cbzLab` on Linux).

The tests run with reflection-based JSON switched off, as the trimmed release
build does (see below), so a stored type that's missing from `StoreJson` fails a
test rather than a release.

To try a build of your own without touching your real settings, point it at a
scratch folder first:

```powershell
$env:CBZLAB_CONFIG_DIR = "$env:TEMP\cbzlab-scratch"
dotnet run --project cbzLab/cbzLab.csproj
```

## Building a distributable executable

Debug builds (`dotnet build`) are fine for development. For a self-contained,
single-file build you can copy to another machine, publish for the target
platform:

```powershell
# Windows
dotnet publish cbzLab/cbzLab.csproj -c Release -r win-x64 --self-contained true

# Linux
dotnet publish cbzLab/cbzLab.csproj -c Release -r linux-x64 --self-contained true
```

These are exactly the commands the project's own release workflow
(`.github/workflows/release.yml`) runs for each platform, so a passing publish
here means the same thing a real release build does.

Release publishes are **trimmed** (`PublishTrimmed`, `TrimMode=partial`): the parts
of .NET and Avalonia the app never calls are left out, which halves the
executable (about 25 MB on Windows). Two consequences for anyone changing the code:

- A trimmed build has no reflection-based JSON. Every type saved to or read from
  the config folder, and every ComicVine response shape, has a source-generated
  serialiser listed in `cbzLab.Core/Services/StoreJson.cs`. A new stored type must
  be added there.
- `partial` keeps cbzLab's own assemblies whole, which is what lets the views'
  name-based bindings (`new Binding("Value")`) find their properties. Switching to
  full trimming would need those turned into compiled bindings first.

Without an explicit `-o`, the output lands in
`cbzLab/bin/Release/net10.0/<rid>/publish/`. Managed dependencies (including
Avalonia's Skia/HarfBuzz native libraries) are collapsed into the single
`cbzLab`/`cbzLab.exe` via `PublishSingleFile` - nothing else needs installing
on the target machine. On Linux, mark the output executable before running it:

```bash
chmod +x cbzLab/bin/Release/net10.0/linux-x64/publish/cbzLab
```

The release's `.deb` and AppImage are made from that published program, on Linux, by:

```bash
packaging/linux/build_packages.sh publish/linux-x64 3.5.0 dist
```

It needs `dpkg-deb` and `mksquashfs` (package `squashfs-tools`), and downloads the AppImage runtime, checked
against a fixed SHA-256. The `.deb` holds a `package-managed` file beside the program, which turns the built-in
updater off so that apt looks after it.

To land the exe somewhere more convenient, add `-o <path>`, e.g.
`-o publish/win-x64`.

**No macOS build.** Avalonia itself targets macOS fine (`-r osx-x64`/
`-r osx-arm64` both work if you want to build it yourself), but the project
doesn't publish or ship one - nobody working on it has Apple hardware to
verify an unsigned, unnotarized build actually runs, and shipping one nobody
can test isn't worth the CI time.

## Dependencies

Every version is set in one place, `Directory.Packages.props`.

| Package | Version | Used for |
|---|---|---|
| `Avalonia` / `Avalonia.Desktop` / `Avalonia.Themes.Fluent` | 12.2.2 | the UI framework itself, desktop windowing, and the Fluent theme (default light/dark chrome - cbzLab's own themes layer on top via `ThemeService`) |
| `Avalonia.Controls.DataGrid` | 12.1.2 | grid view's table control - needs its own `StyleInclude` in `App.axaml`, since `FluentTheme` alone doesn't style it |
| `SharpCompress` | 0.50.12 | reading `.cbr`/RAR archives (`ArchiveService`, in `cbzLab.Core`) |
| `SkiaSharp` | 3.119.4 | cropping and re-encoding pages for Trim Branding Footers (`FooterTrimService`), thumbnails, and telling whether a page is a real image - pinned to the version Avalonia's own renderer uses; never bump it on its own |

`Avalonia.Diagnostics` (the F12 dev-time inspector) is deliberately not
referenced - as of this writing it has no 12.x release compatible with
the core packages.

## Building the Android app

The Android app (`cbzLab.Android/`) isn't part of `cbzLab.sln`, so the desktop build and its CI
never need the Android tools. To build it you need, in addition to the .NET 10 SDK:

- the .NET Android workload: `dotnet workload install android`
- a JDK between 17 and 21 (Android Studio's own bundled JDK is too new)
- the Android SDK with platform 36 and the matching build tools; `dotnet build
  cbzLab.Android/cbzLab.Android.csproj -t:InstallAndroidDependencies -f net10.0-android
  -p:AndroidSdkDirectory=<sdk> -p:JavaSdkDirectory=<jdk> -p:AcceptAndroidSDKLicenses=True`
  installs them

```powershell
$sdk = "$env:LOCALAPPDATA\Android\Sdk"; $jdk = "<path to a JDK 17>"
# debug build for an emulator or a phone
dotnet build cbzLab.Android/cbzLab.Android.csproj -c Debug -p:AndroidSdkDirectory=$sdk -p:JavaSdkDirectory=$jdk
adb install -r cbzLab.Android/bin/Debug/net10.0-android/io.github.fexofenadine.cbzlab-Signed.apk
```

A release build adds the signing key (never kept in the repository; the release workflow reads
it from repository secrets) and produces one APK that runs on arm64, arm and x64:

```powershell
$env:KS_PASS = "<store password>"
dotnet publish cbzLab.Android/cbzLab.Android.csproj -c Release -p:AndroidSdkDirectory=$sdk -p:JavaSdkDirectory=$jdk `
  -p:AndroidKeyStore=true -p:AndroidSigningKeyStore=<keystore> -p:AndroidSigningKeyAlias=cbzlab `
  -p:AndroidSigningStorePass=env:KS_PASS -p:AndroidSigningKeyPass=env:KS_PASS -o publish/android
```

The app's version is read from `cbzLab/cbzLab.csproj`, so one version bump numbers both apps.
Regenerate the adaptive icon with `py branding/apply_logos.py` if the badge artwork changes.

## Project layout

```
packaging/linux/            the .deb and AppImage: build script, menu entry, icon
cbzLab/                    the desktop app
  cbzLab.csproj          project config: net10.0, WinExe, self-contained + single-file on Release
  Program.cs              entry point, AppBuilder setup
  App.axaml / .cs         application start-up; includes cbzLab.UI's shared styles
  MainWindow.axaml / .cs  the desktop window around MainView: its size and position, icon, title,
                           closing, and the self-updater
  Assets/                 icon, logo, bundled schema.json/themes.json (seeded to %APPDATA% on first run)
  Assets/themes/          custom theme JSON files bundled with the app (Synthwave Dark, etc.)
  Services/UpdateService.cs  the desktop-only self-updater
cbzLab.Android/             the Android app: activity, document storage (content uris), asset unpacking,
                           the back button and keyboard handling, around cbzLab.UI's Mobile layout
cbzLab.UI/                  everything the apps show, shared with the Android app
  MainView.axaml / .cs    the desktop's main UI: file list, editor and menu, with the toolbar, grid view
                           and field rows in MainView.Toolbar.cs, .Grid.cs and .Fields.cs. Never
                           assumes a window exists - window-only jobs are left to its host
  Mobile/                 the Android app's own layout: library, editor, sheets and menus
  Actions/                what the menus and buttons do, shared by both layouts (AppActions)
  PageStrip, PageThumbLoader  page thumbnails, read as they scroll into view
  AppStyles.axaml         the Fluent theme and DataGrid styles every app includes
  Dialogs/                 one dialog per .axaml + .cs pair; DialogHost shows a DialogBase dialog
                           inside the window, over a dimmed backdrop
  Converters/              FieldTemplateSelector (widget dispatch)
  FieldUi.cs              what the desktop and phone field rows share: keypad hints, the clipboard
                           menu, the date picker, and the grid's per-field cell binding
cbzLab.Core/                the code shared with the Android app (see docs/ANDROID_PLAN.md);
                           namespaces are unchanged, still cbzLab.Services etc.
  Services/               settings, schema, themes, xml, archives, validation, ComicVine, autosave
  ViewModels/              main/file/field view models - data flow, dirty tracking, composite fields,
                           and UndoHistory
  Models/                  settings, schema, and ComicVine data classes
cbzLab.Tests/              xUnit tests for the pure/injectable services and helpers
```

A few things worth knowing before changing this code:

- Archive writes are crash-safe (`ArchiveService`): a CBZ save normally rewrites only the
  archive's tail in place (`ZipTailSave`), journalling the bytes it replaces first so the next
  start can undo an interrupted save; everything else is built beside the original and swapped in.
  Don't weaken either path.
- `ThemeService` mutates a fixed set of shared `SolidColorBrush` instances
  registered into `Application.Resources` as `Th*` keys. Any
  `DynamicResource`-bound control repaints automatically when a brush's
  `.Color` changes - no dictionary replace needed. Adding a themed control
  usually just means binding to an existing `Th*` brush.
- `ComicInfoXml.Build` layers edits on top of the original raw XML bytes so
  complex elements (`<Pages>`) survive untouched. Parsing and writing are
  DTD-disabled - archive contents are untrusted input.
- The five editor tabs are filters over one shared field list. Tab assignment
  is `SchemaService`'s tab map; unknown fields land on Extras.
- `FieldTemplateSelector` dispatches in a specific order - `MonthCompanion is
  not null` (date fields) → `RowCompanions.Count > 0` (numeric row-sharing,
  e.g. Issue #/Count/Volume) → the normal widget-type switch (entry/text/
  combo). Follow this same order for any new composite field, or it'll fall
  through to the wrong template.
