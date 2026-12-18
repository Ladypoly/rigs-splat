# Changelog

## 0.1.0

First release as a package. The player comes from the RigsUnity test app.

- One component, `RigsPlayer`, opens every archive profile from a file, an address or an embedded asset.
- Public properties and methods for playback, quality and detail. Most changes apply without reopening the clip.
- `Loaded` and `Failed` events.
- Seeking in frame movies goes straight to the target.
- **RIGS → Add to URP renderer** and **RIGS → Create viewer**, plus a warning in the inspector when the renderer feature is missing.
- Builds contain only the shader variants that the player can select.
