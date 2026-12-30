# How the toolkit is split

| Project | Contains | May reference |
| --- | --- | --- |
| `HexTools.Core` | Everything that reads, checks or writes the ROM: `RomDocument` (memory, undo), `RomField` and its subclasses, offsets, text tables, definition files, tiles, compression, sound (`Audio`: WAV and OGG files, BRR samples, the sound chip of the SNES) | No UI framework |
| `HexTools.Wpf` | How it looks: controls, themes, dialogs | `HexTools.Core` |
| `HexTools`, `BasicTools` | The original WinForms controls, used by the WinForms editor | WinForms |

A control in `HexTools.Wpf` only owns a field and shows it. `HexNumberBox`, for example, owns a `NumberField`:

1. `FieldHost` tells the field where it is (`FieldContext`, from the `HexScope` and `RecordPage` around the control) and calls `Load()`.
2. The control shows `field.Value` whenever the field raises `Loaded`.
3. When the user enters something, the control calls `field.SetValue(...)`, which checks it, writes it and records it for undo.

To move to another UI framework later, write new controls against `HexTools.Core`. No offsets, limits or byte orders are known to the controls.
