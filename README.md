**English** | [Español](README.es.md)

# Stardew Valley mod launcher

Portable Windows launcher with mod profiles. A single `.exe`, in English and Spanish.

**[Download the latest version](../../releases/latest)** · It tells you about new versions on start and updates itself with one click.

- **Profiles** of mods with **separate saves** and backups, plus a **no mods** mode with your usual saves.
- **Move saves** between profiles and the original game, optionally removing the content of mods the destination lacks (*Smart*) or all mod content (*Vanilla*).
- **Profile code**: a short text (Nexus ids and, only if it isn't the latest, the version) so your friends get the same mods. Or a `.zip` with the mods inside.
- **Nexus Mods** in a built-in window: use *Manual download* and the mod installs into the profile. It doesn't use the API or ask for keys.
- **SMAPI** included, installed with one click, and optional, reversible Steam setup.
- **English and Spanish**: it follows the Windows language and has a button to switch.

How to use it: [GUIDE.txt](GUIDE.txt).

## Requirements

64-bit Windows 10 or 11 and Stardew Valley 1.6.15 or later from Steam. The Nexus window needs WebView2 (included in Windows 11 and almost every Windows 10); without it, your normal browser is used.

The `.exe` is not signed: Windows may ask for "More info" > "Run anyway".

## Building

GitHub Actions builds every change ([workflow](.github/workflows/build.yml)) from this source and the official components pinned by checksum in `versions.json`; the game is not needed. Versions after 1.3.0 are published that way and can be verified with `gh attestation verify Launcher-Stardew.exe --repo andressj4/stardew-mod-launcher`.

## License

[MIT](LICENSE). It covers this project's code; included third-party components keep their own licenses ([NOTICE.md](NOTICE.md)).

## Notices

Fan project, not affiliated with ConcernedApe, Nexus Mods or Valve. Mods belong to their authors and are not included here. Third-party components: [NOTICE.md](NOTICE.md).
