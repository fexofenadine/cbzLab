<img src="../cbzLab/Assets/logo.png" width="120" alt="cbzLab logo">

# Using cbzLab

## Installing

- **Windows** - download `cbzLab-<version>-win-x64.exe` from the
  [releases page](https://github.com/fexofenadine/cbzLab/releases) and run it. Nothing is installed.
- **Debian 12, Ubuntu 22.04, Mint 21 and newer** - use the APT repository, below, or the `.deb` from the
  releases page.
- **Other Linux distributions** - download the `.AppImage`, or the plain `linux-x64` program, make it
  executable (`chmod +x`) and run it.
- **Android** - see [cbzLab for Android](#cbzlab-for-android).

With the [APT repository](https://fexofenadine.github.io/apt/) added once, cbzLab updates with the rest of
your system (available from the first release after 3.4.0):

```bash
sudo curl -fsSLo /etc/apt/sources.list.d/fexofenadine.sources https://fexofenadine.github.io/apt/fexofenadine.sources
sudo apt update && sudo apt install cbzlab
```

**Help → Check for Updates** downloads and installs a new version on Windows, and for the AppImage and
plain Linux program. The `.deb` has no such item, since apt does it.

## Opening files

- **File → Open** (Ctrl+O), the toolbar button, or pass paths on the command line:
  `cbzLab.exe "C:\comics\Batman 001.cbz" "C:\comics\Batman 002.cbz"`.
- CBZ/ZIP and CBR/RAR are both supported for reading. Mislabelled files (a RAR
  renamed to .cbz, say) are detected by content, not extension.
- Recently opened files live under **File → Open Recent**.
- **File → Library Folders** remembers the folders your comics live in. **Look for New
  Books** scans them again and opens whatever isn't open yet; if open books have gone from
  the disk it offers to take them off the list. Forgetting a folder leaves its books alone.
- **File → Open Folder** (Ctrl+Shift+O) opens every book in a folder. **File → Include
  Subfolders** sets whether it looks inside subfolders too. A long scan can be cancelled, and
  folders that couldn't be read are listed.
- You can also drag books and folders from your file manager onto the window, or give folders
  on the command line.

## The editor

![The editor with All Fields toggled on, Solarized Light theme](screenshots/allfields-solarized-light.png)

- Open files appear in the left sidebar with a small cover thumbnail (taken
  from the first image in the archive), the filename, and a derived subtitle
  (series/number/volume). A coloured dot marks unsaved changes.
- Above the file list, a **Filter files…** box narrows the sidebar by filename
  or subtitle - this is separate from the field search box lower down, which
  only searches fields within the file(s) currently open in the editor.
- The box beside **OPEN FILES** lists only the books that need something: **Unsaved**,
  **With problems**, or missing a series, number, title, year, publisher, writer or
  summary. A book you're filling in stays listed until you choose again.
- Double-click a cover for a larger, full-resolution view. Click the picture to switch
  between fitting the window and full size.
- The sort dropdown next to it offers **Name**, **Series / No.**, and
  **Modified** (unsaved files first). Name and Series/No. sort only update when
  you change the sort mode or the filter - not on every keystroke while you're
  editing a field, so the list doesn't reorder itself under your cursor mid-edit.
  Modified updates live as files become dirty, since that's the whole point of it.
- Selecting a single file shows a larger cover and title banner above the
  search box; it's hidden during batch editing since it wouldn't apply to
  more than one file.
- Metadata fields are grouped into five tabs: **Basic Info**, **Publication**,
  **Creators**, **Story** and **Extras**. The tabs filter one shared form - they're
  views onto the same data, not separate pages.
- **View → View Raw XML** (also a toolbar button) shows the book's whole ComicInfo.xml, including
  edits not yet saved, as text you can edit; **Apply** replaces the book's metadata as one undoable,
  unsaved edit.
- By default only fields with values are shown. Toggle **All Fields** (toolbar or
  View menu) to see everything, including empty fields.
- The search box above the tabs filters the current tab's fields by label or value.
- Hover any field label for a tooltip explaining what the field is for.
- Fields not part of the official ComicInfo v2.0 schema that are found in your
  files are registered automatically, appear on the **Extras** tab, and are
  remembered between sessions. The **Extras** toggle shows/hides them.
- **Publication Date** (Publication tab) is one box over ComicInfo's separate
  Year, Month and Day. Type a full date in your own locale's order, a month and
  year (`03/2019`, `March 2019` or `2019-03`), or a year alone - a partial date
  stays partial rather than gaining a day of 1. The year needs all four digits,
  so a half-typed date isn't applied until it's complete. The calendar button
  beside it picks a full date instead; cancelling it leaves the date as it was.
- Single-line fields (Writer, Publisher, Imprint, and so on) remember what you've
  typed into them before. A small picker button appears beside the field once
  it has any history - click it to pick a recent value instead of retyping.
  Doesn't apply to multi-line fields (Summary, Notes) or dropdown fields (which
  already have their own curated list of options).

## Undo and redo

**Edit → Undo** (Ctrl+Z) and **Edit → Redo** (Ctrl+Y or Ctrl+Shift+Z) step back
and forward through changes to field values, across every open book. The menu
names the step it would act on ("Undo Find & Replace").

- Typing in a field is one step, however many keystrokes, until you leave the
  field. A batch edit is one step for every book it touched.
- A tool run is one step too, whatever it changed: Find & Replace, Guess from
  Filename, Auto Page Count, Paste XML, Copy Fields, a ComicVine match.
- While the cursor is in a field, Ctrl+Z undoes your typing in that box, as in
  any text box. Click elsewhere first, or use the Edit menu, for the app's undo.
- Undo reaches back past a save (the book is simply unsaved again), but not past
  closing or reverting a book, which forget that book's steps.
- Undo and Redo are on the toolbar by default; Tools → Customize Toolbar adds, removes and reorders buttons.

## Batch editing

![Batch mode with three files selected, showing mixed-value sentinels, GitHub Light theme](screenshots/batch-github-light.png)

- Select multiple files in the sidebar (Ctrl-click / Shift-click). The editor
  switches to batch mode and a panel appears listing the files in scope.
- Fields where the selected files agree show the common value. Fields that differ
  show a coloured *"(multiple values - edit to override all)"* placeholder.
- Anything you type or pick applies to **every** selected file, immediately marking
  them all dirty. Untouched fields keep their per-file values.
- Dropdown fields in batch mode become a picker listing each distinct value with a
  count of how many files carry it - click one to apply it to the whole selection.
- Search is disabled while in batch mode.
- **Copy Fields to Rest of Selection** (right-click a file within a multi-select):
  copies the right-clicked file's own field values onto every other selected
  file. Only overwrites the fields you tick in the confirmation list - Number
  and Page Count start unticked since they're almost always specific to one
  issue.

## Grid view

![Choose Columns dialog over the grid view, Dracula theme](screenshots/columns-dracula.png)

The **Grid View** toggle (toolbar, far right) swaps the whole sidebar+editor
layout for a full-width table of your open files - one row per file, one
column per field, useful for spotting which books are missing a field at a
glance. A dot in the leftmost column marks unsaved files, same as the
sidebar. Right-click the grid, or **View → Choose Grid Columns…**, to pick
which fields appear - defaults to Series, Number, Writer, Publisher, listed
in a curated "most likely wanted" order rather than raw schema order; your
choice is remembered either way. The grid is backed by the same file list as
the sidebar, so it already reflects your current sort and filter.

Cells themselves are read-only - editing happens back in the normal view.
**Double-click** any row to jump straight there for that one file, regardless
of anything else you've selected. **Right-click** adapts to your selection:
one file offers "Edit This Book", several offer "Edit N Books in Batch
Editor". Your selection carries across the toggle either way - switching
into grid view seeds it from whatever's selected in the sidebar, switching
back out (via the toolbar toggle, not double/right-click) does the reverse.

The toolbar is split into titled groups (File, Edit, Tools, Archive, View). Its buttons are icons; hover over one for its name and what it does.
(Settings → "Show toolbar buttons as icons" switches back to text buttons.) If the
toolbar is wider than the window, small arrow buttons appear at each end to scroll
it left/right rather than wrapping to a second row.

## Keyboard navigation

- **Ctrl+1** through **Ctrl+5** jump straight to a tab; **Ctrl+Tab** /
  **Ctrl+Shift+Tab** cycle through them.
- **F6** moves keyboard focus to the file list; **Shift+F6** moves it to the
  search box in the editor pane.
- Right-click any single field for **Revert to Saved**, which discards a
  pending edit to just that one field (single-file mode only).

## Saving

- **Save** (Ctrl+S) writes the selected file(s) back in place, same format and path.
- **Save As** (Ctrl+Shift+S) writes a single file to a new path, as CBZ or CBR.
- **Save All** (Ctrl+Alt+S) writes every file with unsaved changes, showing a
  confirmation list with a per-file format selector first.
- Values are validated on save (whole-number fields, Month 1-12, Day 1-31, a
  four-digit Year, no negative counts, the Community Rating range and so on).
  Problems are listed with suggested fixes and you can fix or save anyway.
- A file whose ComicInfo.xml isn't valid XML opens with an empty form and a
  warning: saving it replaces that ComicInfo.xml with only what you've filled in.
- Numeric fields also validate as you type: an invalid value gets a red outline
  and an inline message straight away, rather than waiting until you save.
- Saves are crash-safe. A CBZ save normally rewrites just ComicInfo.xml at the end
  of the archive, which is fast even on a network share; the bytes it replaces are
  journalled first, so if cbzLab stops mid-save the next start puts the book back.
  Other saves build the new archive beside the original and swap it in when complete.
- If another program changed a book after cbzLab opened it, saving asks before
  replacing that book's metadata.
- Page images are never re-encoded by a save, and any `<Pages>` element in the
  existing XML is kept - only the flat metadata elements, and the cover mark (below),
  are touched.

## Pages and the cover

The **Pages** button beside the cover in the editor shows the book's pages as
thumbnails (read-only). Select one and choose **Set as Cover**, or double-click it,
to mark it as the book's front cover in ComicInfo.xml (`Type="FrontCover"` in
`<Pages>`). Readers that honour it, and cbzLab's own thumbnails, show that page as
the cover. It's an edit like any other: unsaved until you save, and undoable.
**Use Default Cover** removes the mark. Pages load only while the strip is open.

![The page strip open under the editor header, with page 3 marked as the cover, Catppuccin Mocha theme](screenshots/pagestrip-catppuccin-mocha.png)

## Exporting the list

**File → Export List as CSV…** saves the file list as a spreadsheet: one row per
book, as currently filtered and sorted, with its name, path and the grid's columns
(Choose Grid Columns picks them). Values are as shown, unsaved edits included.
It's written as UTF-8 with a byte-order mark, so Excel shows accented names correctly.

## CBR (RAR) writing - important

Reading CBR needs nothing extra. **Writing** CBR requires an external tool because
the RAR format can only be created by WinRAR's own `rar.exe`:

- If WinRAR is installed, CBR saves work fully - in-place updates and CBZ→CBR
  conversion. cbzLab finds `rar` on your PATH or in WinRAR's default install
  folder, or you can set the path in Settings (pointing it at `WinRAR.exe` uses
  the `Rar.exe` beside it).
- 7-Zip **can't create RAR archives**, so it isn't used even if configured -
  asked to anyway, it quietly writes its own 7z format under a `.cbr` name.
  Every CBR save is also checked for the RAR signature before it replaces
  anything. If you don't have WinRAR, save as CBZ instead (arguably the better
  format anyway).
- Saving in the other format writes a **new file** beside the original, which
  is kept. If a file with the new name already exists, you're asked before it's
  replaced.

## Tools

- **Guess from Filename** - parses Series, Number, Volume and Year out of the
  selected file(s)' own filename, plus Count from a miniseries marker like
  "(of 12)", falling back to the parent folder name for Series when the filename
  alone doesn't have enough to go on. Release tags such as "(Digital)" or
  "[c2c]" are ignored rather than read as part of the series name. Only fills
  fields that are currently empty; never overwrites anything you've already
  set. Works across a whole batch selection, since each file's own path is
  used independently.
- **Auto Page Count** - counts image files in each selected archive and writes the
  result to its Page Count field. Also runs automatically on open (fills the field
  only when it's empty, without marking the file unsaved - it's written along
  with your next real edit; configurable in Settings). macOS leftovers such as
  `__MACOSX` folders and `._` files are never counted as pages.
- **Number in Sequence** - sets Issue # on the selected books to consecutive numbers,
  in file name order (2 before 10), from whichever number you choose.
- **Find Duplicates** - looks through every open book for copies: the same pages, even
  with other file names or metadata (CBZ only), or the same series, volume and issue
  number. All but the fullest copy start ticked, and the ticked ones are then selected
  in the list. No file is deleted.
- **Edit Pages** - removes or reorders one book's pages. Select pages and use the buttons,
  Delete, or Alt+Up / Alt+Down, then save the result as a new CBZ; the original is never
  changed. Pages are copied exactly, page entries in the metadata follow their pages, and
  pages are only renamed if their order changed. Only pages and metadata are carried over,
  not any other file in the archive.
- **Save as Template** / **Apply Template** - keeps some of a book's values, such as
  publisher, imprint and creators, under a name, and puts them on the selected books
  later. By default only empty fields are filled.
- **Convert CBR to CBZ** - makes a CBZ beside each selected CBR. Every page is compared
  with the original before the new file is kept; an existing file is never replaced,
  and the CBR stays where it is. The list then shows the CBZ, with any unsaved edits
  saved in it. Desktop only; it needs no RAR tool.
- **Check for Damage** - reads every page of the selected books and lists any that are
  damaged, cut short, empty or not an image. It changes nothing.
- **Compact Archive** - removes the few KB of old metadata a quick save can leave
  inside a CBZ.
- **Validate All Open Files** - checks every open book as a save would, and lists the
  problems in one place.
- **Extract Publisher/Year from Summary** - fills those fields from a summary that starts
  with them.
- **Copy ComicInfo.xml** - puts the current file's ComicInfo.xml (with your pending edits)
  on the clipboard.
- **Paste ComicInfo.xml** - replaces the current file's metadata from ComicInfo XML on the
  clipboard. Handy for cloning metadata between files.
- **Find & Replace** - replaces text in one field, or in **All fields** at once,
  across the selected files (every open file when none are selected). Tick
  **Regular expression** for patterns: `^(\S+) (.+)$` replaced with `$2, $1` turns
  "Elena Marsh" into "Marsh, Elena". Before anything changes you're told how many
  values and files it would touch, with an example of one change.

    ![Find & Replace confirming a regular-expression change to the Writer field, Gruvbox Dark theme](screenshots/findreplace-gruvbox-dark.png)

- **Rename Files from Metadata** - renames the selected files (every open file when
  none are selected) from a pattern such as `{Series} #{Number:000} ({Year})`. Any
  ComicInfo field can go in braces; `{Number:000}` pads a number to three digits.
  A field with no value leaves nothing behind, brackets and `#` included, and
  characters a file name can't hold are replaced. Every new name is shown before
  anything happens, updating as you type the pattern. A file whose new name is
  already taken, on disk or by another book in the same rename, is left as it is:
  nothing is ever overwritten. Files are renamed where they are, contents
  untouched, and the pattern is remembered for next time. Desktop only.

    ![Rename Files from Metadata previewing seven books, Nord theme](screenshots/rename-nord.png)

## Settings, themes and storage

![Settings dialog, Tokyo Night theme](screenshots/settings-tokyo-night.png)

**Tools → Settings** covers theme, editor font size and font (any font installed
on your computer), default field
visibility, default save format, batch-save confirmation, auto page count,
recent-files length, the RAR tool path, whether the first opened file is
auto-selected, whether the sidebar filter clears when new files are opened,
when live field validation runs (as you type / when you leave the field /
off), how many recently typed values are remembered per field, which page of
the archive becomes the cover thumbnail (first or last), whether fields fill
the available editor width or stay capped at a fixed width, whether the last
active tab is remembered between sessions, whether the toolbar shows icons or
text, and a compact spacing option that fits more on screen.

A **Reset to Defaults** button in the same dialog resets all of the above
back to their defaults (confirmed first, since it includes your ComicVine
API key). It only touches your preferences - auto-discovered unofficial
fields, recently typed values, and cached ComicVine lookups are separate
accumulated data and aren't affected.

**Online metadata lookup (ComicVine)** - off by default, near the bottom of
Settings. Turning it on reveals an API key field (get a free one at
comicvine.gamespot.com/api), a Test Connection button to check the key works,
and an "always review matches before applying" option - and adds a **Search
ComicVine** action (Tools menu and toolbar) that's otherwise not present
anywhere in the app at all.

Search ComicVine looks up a single selected file's series (using its own
Series field if set, or a filename/folder guess otherwise), then helps you
find the matching issue - confirming an auto-match rather than applying it
silently, since issue-number matching can be genuinely ambiguous (variant
covers, facsimile editions, reprints). A series you've already matched is
remembered, so tagging several issues from the same run only needs one real
search. Once an issue is confirmed, a review dialog names the series and issue
it matched, and shows only the fields where ComicVine's data actually differs
from what's already in the file - current value and proposed value shown side
by side - so you can judge each one before it's applied. Nothing is written
unless you tick it and confirm. If the remembered series turns out to be the
wrong one, **Change Series…** (in the issue list or the review) searches again,
and remembers the series you pick instead.

Selecting **multiple files** and running Search ComicVine does one series
search for the whole batch, then matches each file to its own issue
individually - every file always gets its own matched data, never one
file's values forced onto the rest. The review step covers every matched
file at once: a field where every file's match agrees (Writer, Publisher,
Characters, and similar series-level facts) shows as a single line and is
ticked by default; a field that actually differs across the matched files
is flagged and left unticked, listing every distinct value and how many
files carry it, since that's exactly the situation worth a second look
before applying - it might be a genuine change partway through the run, or
it might be a mismatch. Fields that are naturally expected to vary issue to
issue (Number, Title, dates, Summary) aren't held to that comparison at
all. When a file's issue has to be picked by hand, **Skip This Book** leaves
it out and carries on with the rest, and **Cancel All** stops the whole run
with nothing changed. Any file that's skipped is named at the end so it can be
re-run on its own.

Two more preferences are remembered automatically, without a Settings control,
since they're already directly adjustable in the main window itself: the sidebar
sort mode (the dropdown above the file list) and the window's size and position,
including whether it was maximised.

Everything lives in `%APPDATA%\cbzLab` (`~/.config/cbzLab` on Linux), unless the
`CBZLAB_CONFIG_DIR` environment variable names another folder - handy for trying
a build without touching your real settings, or for a portable copy:

| File / folder            | Purpose                                              |
|--------------------------|------------------------------------------------------|
| `cbzLab_settings.json`   | preferences and recent files                         |
| `schema.json`            | field definitions - editable, kept current (see below) |
| `schema_extra.json`      | auto-registered unofficial fields                    |
| `recent_values.json`     | recently typed values per field, for the picker      |
| `templates.json`         | saved templates                                      |
| `comicvine_cache.json`   | cached ComicVine lookups - issue lists refresh daily, searches weekly |
| `themes.json`            | built-in theme definitions - editable, kept current (see below) |
| `themes\*.json`          | custom themes, one file per theme                    |
| `bundled_state.json`     | which bundled version of the two files above is installed |
| `autosave\`              | crash-recovery drafts of unsaved edits               |
| `save-journal\`          | what a save in progress would need to be undone       |
| `thumbnails\`            | cover thumbnails, rebuilt as needed                  |
| `logs\cbzLab-yyyyMMdd.log` | one plain-text log file per day, kept 30 days (Settings → Open logs folder) |

`schema.json` and `themes.json` are updated from each new release. A copy you've
never edited is replaced by the new version; one you have edited keeps your
changes and only gains what's missing (new themes, new fields). To start over
from the current defaults, delete the file - it's recreated on next launch.

A settings file that won't parse (a typo in a hand edit, say) isn't overwritten:
it's renamed aside as `<name>.unreadable-<date>` and defaults are used, so you
can fix it and put it back. Settings → Export/Import backs up everything here
except `autosave\`, `save-journal\`, `thumbnails\` and `logs\`, and leaves out your
ComicVine API key.

To make your own theme, copy one of the files in `themes\` (e.g.
`Synthwave Dark.json`), rename it - the filename becomes the theme name - and
change the colour values. Keys you omit fall back to Solarized Dark. Themes are
picked up at launch and apply instantly when selected, no restart needed. Keys
beginning with `_` are treated as comments.

## cbzLab for Android

The same editor, on a phone or tablet. It's built from the same code as the desktop app, so
the fields, validation, batch editing, ComicVine lookup, Combine Archives and Trim Branding
Footers all behave the same way. Install `cbzLab-<version>-android-arm64.apk` from the
[releases page](https://github.com/fexofenadine/cbzLab/releases) (Android 8 or later; you may
need to allow installing apps from your browser or file manager the first time). That one suits
nearly every phone made since about 2017. Older 32-bit phones need `cbzLab-<version>-android-arm.apk`
instead, and x86 devices such as emulators and some Chromebooks `cbzLab-<version>-android-x64.apk`.
If you pick the wrong one, Android says the app isn't compatible and nothing is installed.

**How it looks.** Since 2.5.0 the Android app has a layout of its own, in Google's Material
Design: a list of your books with an **app bar** along the top (search, sort, and **⋮** for the
rest), a round **+** button for opening books, and the editor as a screen of its own with a **←**
back arrow. On a tablet, or anywhere 840 units wide or more, the list and the editor sit side by
side. Short messages ("Saved 1 file") appear briefly along the bottom of the screen instead of in a
status bar.

**Colours.** Settings → Colours chooses between **System colours**, which follow your wallpaper
and the phone's light or dark setting (Android 12 or later; older phones get a palette from the
cbzLab logo), and **cbzLab theme**, which uses any of cbzLab's themes.

**Settings apply as you change them**, as in Android's own settings: there's no Save button, a new
theme repaints straight away, and the back arrow (or Back) closes Settings with everything kept.
A typed setting such as the ComicVine API key applies once you leave its box.

**Opening books.** Tap **+** (or **Open books** on an empty list). **Open books** uses Android's
own file picker and can select several books at once; **Open a folder** opens every `.cbz` and
`.cbr` in a folder and its subfolders; the five most recent books are listed underneath. Choosing
"Open with cbzLab" on a `.cbz` or `.cbr` in a file manager or a download opens it directly.

**Folders.** Android asks once whether cbzLab may use a folder, and the permission lasts across
restarts. Android doesn't allow choosing the top of Download or of the internal storage itself, so
pick a folder inside them.

**Other file managers.** Open books uses Android's document picker, which lists the storage of
every app that offers it (open its side menu to see them). **Open with another app** asks Android
for every app that can hand over a file, such as Solid Explorer or Material Files, including their
network drives, and **Open a folder with another app** does the same for folders (not every file
manager can, and those that can't aren't listed). Books that arrive this way may be read-only, or
slow to open over a network; if Save can't write back you're told, the original is left alone, and
**⋮ → Save as** lets you choose somewhere writable.

**Editing.** Tap a book to edit it. Swipe sideways across the fields, or tap the tabs, to move
between Basic Info, Publication, Creators, Story and Extras. Fields with a fixed list of choices
open a list from the bottom of the screen, and the date has a calendar button as well as being
typed. Long-press a field for Cut, Copy and Paste, **Undo changes to this field**, and **About this
field**, which explains what it's for. Whole-number fields open the number keypad. The **Save**
button carries a dot while the book has unsaved changes; **⋮** has Undo and Redo (naming the step,
as on the desktop), Save as, Revert, Close, Show all fields, and the tools (Guess from filename,
Count pages, Number in sequence, Copy or Paste ComicInfo.xml, templates, Edit pages, Trim branding
footers, Check for damage, Compact archive). Tap the cover to see it full size. The library's **⋮** has Undo and
Redo too, along with Find and replace, Validate all and Find duplicates.

**Several books at once.** Long-press a book to start selecting, then tap others to add or remove
them. The app bar shows how many are selected, with **Select all**, **Edit together** (the pencil),
**Save** and **⋮** (Close, Search ComicVine, Guess from filename, Count pages, Find and replace,
Copy fields from one book to the rest, Combine into one book). **✕** or Back stops selecting. Closing books offers **Undo** for a
few seconds.

**Grid view.** **⋮ → Grid view** shows the books as cards: the cover, with the details chosen in
**⋮ → Choose grid details** underneath. Tap a card to edit it, long-press to start selecting.

**Back.** Back closes an open menu or dialog first, then stops selecting or searching, then goes
from the editor to the list. Back from the list leaves the app, after asking about unsaved edits.
Rotating the phone keeps your books, your edits and the open tab.

**Saving.** Save writes over the book you opened, then reads it back to check it; the original
is kept aside until that check passes and put back if it fails. If a save can't be completed
you're told, and the book is left as it was. If Android closes the app in the background, unsaved
edits are recovered the next time you open it.

**CBR files.** They open and can be edited, but cbzLab can't write a CBR on Android, because
that needs an external RAR program. Saving a book that came as a CBR asks where to save a CBZ
copy; the original CBR is never touched.

**Not on Android.** Open Containing Folder, Rename Files from Metadata (Android hands cbzLab
documents, not files it can rename), Convert CBR to CBZ, Library Folders, Export List as CSV, View Raw XML, the RAR tool setting, the editor font and layout settings, the
folder shortcuts in Settings, the customisable toolbar, and the self-updater (install new versions
from the releases page).

### How it compares

| Feature | Desktop | Android |
| --- | --- | --- |
| Open, edit, validate and save CBZ | Yes | Yes, saved over the original document |
| Open and edit CBR | Yes | Yes |
| Write CBR | With an external RAR tool | No: saves a CBZ copy instead |
| Batch editing, Find & Replace, Copy fields | Yes | Yes (long-press to select) |
| Undo and redo | Yes | Yes, from the ⋮ menus |
| Rename files from metadata | Yes | No |
| ComicVine search, single and batch | Yes | Yes |
| Combine Archives, Edit Pages, Trim Branding Footers | Yes | Yes; very large books are slower on a phone |
| Convert CBR to CBZ | Yes | No: Save as makes a CBZ copy |
| Find Duplicates, Check for Damage, templates | Yes | Yes |
| Library Folders | Yes | No |
| Open Folder | Yes | Yes, through Android's folder picker |
| Autosave and crash recovery | Yes | Yes, also when the app is put in the background |
| Settings export and import | Yes | Yes |
| Keyboard shortcuts | Yes | Only with a keyboard attached |
| Self-update | Yes, or through apt | No |
