# Changelog

## [1.1.0] - 2027-01-01

### Added

- `IEquipmentProjectLayoutPage` and `EquipmentPageFrame`: a project page can lay out the whole window (list, preview with a bottom strip, value column) and share the window tabs.
- `EquipmentPictureStage`, `EquipmentBrowser` and `EquipmentPropertyRows` for project pages that draw layered sprites, picture lists and serialized value rows.
- `EditorViewport.TryProject` and `EditorViewport.ScreenToWorldShift`.

### Changed

- Rebuilt the assembly window on Editor Tool Kit: picture list on the left, large preview with matching parts below, value rows with per-value revert on the right.
- Part contribution values are now written with Save like every other value, instead of immediately.
- Changing or removing the core counts as an unsaved change.
- The Editor assembly now depends on `com.llcrowe.editor-tool-kit`. The runtime assembly still references only UnityEngine.

### Fixed

- Releasing the mouse outside the preview no longer leaves the preview drag active.

## [1.0.0] - 2026-08-17

### Added

- Initial public package release.
- Added `BindBuffCallbacks<TBuff>` for cast-free, type-checked game buff integration.
- Added EditMode regression tests for recursive equipment stats and per-part buff callbacks.

### Fixed

- Recursively collect stat modifiers from root parts and every descendant.
- Replace registered equipment's full modifier snapshot once per assembly change, preventing duplicate stat application.
- Keep unregistered assembly edits from mutating live game stats.
