# Changelog

## 0.1.3

- The converter preview now needs RIGS Converter 1.3.1 or newer, whose package name is `com.sidequest.creator-sdk.rigs-converter`.

## 0.1.2

- The package name is now `com.sidequest.creator-sdk.rigs-player`. Remove `com.sidequest.rigs.player` from a project before you install this version.

## 0.1.1

- Curve-coded movies now use the profile name `anim-1`. Files with the old name `mint-gs-1` still play. Version 0.1.0 cannot open files with the new name.

## 0.1.0

First release as a package. The player comes from the RigsUnity test app.

- One component, `RigsPlayer`, opens every archive profile from a file, an address or an embedded asset.
- Public properties and methods for playback, quality and detail. Most changes apply without reopening the clip.
- `Loaded` and `Failed` events.
- Seeking in frame movies goes straight to the target.
- **RIGS → Add to URP renderer** and **RIGS → Create viewer**, plus a warning in the inspector when the renderer feature is missing.
- Builds contain only the shader variants that the player can select.
