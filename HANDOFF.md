# Cross-device handoff

Stage sources (2026-12-12) — [model binding and test levels](docs/aurelia-acoustics.md). SampleScene starts with the model stage and Aurelia when available. If the separate acoustics bank is missing it uses StemHall. The eight original emitter objects are playback templates. Their runtime positions come from the imported stage. No song bank rebuild is needed for this change.

Listening player (2026-12-12) — [controls, movement limits and A/B test](docs/concert-hall.md). Open SampleScene and play. Press C for the headphone-wearing listener, E to sit, arrows to change seats and Shift+1/2 to store two poses. The rig is imported with Aurelia.hallmap. Reimport that asset if the old hall is still cached. No external character package or extra listener is needed.

Dynamic hall audio (2026-12-12) — [Aurelia setup, architecture and impulse tests](docs/aurelia-acoustics.md). After normal song provisioning run `python build_aurelia_bank.py <Ambisonics.wproj> <WwiseConsole.exe> --probe`. The separate Windows and Mac banks are local build outputs. Check **Aurelia 动态声场** in the Esc mixer. Without that bank existing playback and Hall B remain available.

Concert hall (2026-12-12) — [Aurelia scene, listening positions and validation](docs/concert-hall.md). Open SampleScene and press End for the rear balcony, Home for the front or V for an unobstructed view. All model data is generated on import.

User song import & lab spatial editor (2026-11-29): see [docs/import-songs.md](docs/import-songs.md). The player now merges the lab interactive 3D/overview spatial editor and macOS runtime support (`tools/macos/`) with the governance architecture, and adds runtime **Import New Song** (`导入新歌`) supporting stem folders, GPU/CPU stereo separation (`AudioSeparation-Demo/runtime/python.exe` + `engine/worker.py`, plus GUI fallback), and Wwise-free portable song packages (`song.json` + `SoundBanks/<Platform>/Stems_<id>.bnk`). User songs persist in `<persistentDataPath>/UserSongs/library.json` and load dynamically via `AkUnitySoundEngine.AddBasePath` without modifying `Init.bnk` or `StreamingAssets`.

Spatial layout preset (2026-11-28): see `docs/spatial-layout/README.md`. In the running app, press Esc, open the spatial editor, and choose the Hall B preset. It includes the stage layout, two early reflections and six wet returns. Generate the new `SpatialHallPreset.bnk` along with the song banks before use. The design JSON is not a runtime import file; use the app's Save Layout function for version-2 runtime layouts.

Open `WwiseUpmix` in Unity 2022.3.62f3c1. This snapshot includes project source, scenes, settings, package manifests, Wwise integration source, and the bank-generation script.

Wwise integration: 2025.1.8.4193, SDK 2025.1.8 build 9170. Install matching Wwise platform binaries on each device; native libraries and debug symbols are excluded from this source snapshot.

The CLI searches the extracted directory named `音源分离 (1).zip` in the repository root for stem WAVs. Media inputs, generated SoundBanks, build outputs, SDK archives, `AudioSeparation-Demo/`, `Upmix-full-2026-11-2/`, and Unity caches remain local and are not uploaded. Obtain these separately or regenerate the banks before testing playback. `build_song_banks.py` requires a source Wwise project and the Wwise console executable as its two arguments. For single user songs and cross-device portable packages, use `build_user_song.py` (see [docs/import-songs.md](docs/import-songs.md)). The cached project under Library is not versioned.

Windows native playback contracts and Windows/macOS standalone builds were validated in the governance worktree. For the optional macOS twelve-channel device check, provision the separate MTRX714_Check.bnk alongside the song banks. Physical macOS playback and speaker mapping require the target hardware.

Before changing code: fetch, inspect status and pull --ff-only on a clean branch. After a task: validate, commit, push and verify the remote commit. Use separate branches for simultaneous work across devices.

For module ownership, migration decisions, validation and open work, see [the architecture map](docs/architecture.md).
