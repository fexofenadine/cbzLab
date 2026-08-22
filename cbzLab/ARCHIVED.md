# Archived — this WinUI 3 version of cbzLab is no longer maintained

As of 2026-08-27, active development has moved entirely to **`cbzLab.Avalonia/`**,
which reached feature parity with this WinUI 3 original, is cross-platform
(Windows + Linux), and is now versioned `2.0.0` with the beta tag dropped.

This folder is kept for historical reference only:

- It's no longer part of `cbzLab.sln`'s active build (removed via `dotnet sln remove`).
- No further fixes or features will land here.
- Full commit history and the WinUI-era changelog remain in place — see
  `CHANGELOG.md` at the repo root for that history, and the design notes for the
  Avalonia port's own development log.

If you're looking to build or run cbzLab today, use `cbzLab.Avalonia/` instead —
see the repo root `README.md`.
