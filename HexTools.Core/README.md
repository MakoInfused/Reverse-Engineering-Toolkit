# How the toolkit is split

| Project | Contains | May reference |
| --- | --- | --- |
| `HexTools.Core` | Everything that reads, checks or writes the ROM: `RomDocument` (memory, undo), `RomField` and its subclasses, offsets, text tables, definition files, tiles, compression, sound (`Audio`: WAV and OGG files, BRR samples, the sound chip of the SNES), patches (`Patches`), project files and emulators (`Projects`) | No UI framework |
| `HexTools.Wpf` | How it looks: controls, themes, dialogs | `HexTools.Core` |
| `HexTools`, `BasicTools` | The original WinForms controls, used by the WinForms editor | WinForms |

A control in `HexTools.Wpf` only owns a field and shows it. `HexNumberBox`, for example, owns a `NumberField`:

1. `FieldHost` tells the field where it is (`FieldContext`, from the `HexScope` and `RecordPage` around the control) and calls `Load()`.
2. The control shows `field.Value` whenever the field raises `Loaded`.
3. When the user enters something, the control calls `field.SetValue(...)`, which checks it, writes it and records it for undo.

To move to another UI framework later, write new controls against `HexTools.Core`. No offsets, limits or byte orders are known to the controls.

## Addresses of the console

The toolkit does not assume how a cartridge is laid out. `BankLayout` describes it: the size of a bank, where it starts, and which banks there are. An editor which knows its game opens
the ROM with `RomDocument.Open(data, layout)`. Without a layout, only offsets in the file work. `SnesCartridge` has LoROM and HiROM, and `SnesCartridge.FindLayout` finds the one of a SNES ROM with its header.

## Lists which grow

`DefinitionFile` shows a list from a file next to the editor. Editors can store new entries somewhere else, for example in the ROM: they set `IListAddition`, or bring their own list
with `IGrowingList`. `RecordPage` has the buttons for it, and lets the user sort a list by ID, by name or in a custom order.

## Projects and patches

A project file is JSON and the same for every editor. An editor only brings the extension (`ProjectFileKind`), so `.lotss` files are project files of the DBZ LotSS Editor.

```json
{
  "Version": 1,
  "BaseRom": "..\\roms\\game.smc",
  "BaseRomCrc32": "D0C9708A",
  "Patch": "My Hack.ips",
  "Emulator": "C:\\Snes9x\\snes9x-x64.exe",
  "EmulatorArguments": "\"{rom}\""
}
```

* Paths are complete, or start at the folder of the project file. Both `\` and `/` work.
* `BaseRom` is only read. Everything which is different is in `Patch`.
* `BaseRomCrc32` is the checksum of the ROM for which the patch was made, including a header of 512 bytes when there is one. Without it, every ROM is taken.
* `{rom}` stands for the ROM to test. It is added at the end when it is missing.
* Other fields are kept, so an editor can add its own.

`RomProject.Build` returns the changed ROM, and `RomProject.CreatePatch` the patch for one. It tries the patch before it returns it.

To add a patch format, write a class with `IPatchFormat` and add it to `PatchFormats.All`. The dialogs and the project files know it from then on, by its extension. The same goes for the compression of a game: `TileCompressions.Register` adds it to everything which lists them.
