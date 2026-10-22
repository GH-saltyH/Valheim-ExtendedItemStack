# ExtendedItemStack

**Author:** saltyH  
**Version:** 1.0.0 (source prototype)

Independent, source-maintainable Valheim BepInEx/Jötunn plugin implementing the three features identified in the uploaded BiggerItemStack_enhanced.dll: stack multiplier, item weight multiplier, base player carry-weight multiplier, and multiplayer config sync.

## Build (Visual Studio 2022)

1. Install Valheim, BepInExPack Valheim and Jötunn in the same game/profile.
2. Open `ExtendedItemStack.csproj` in Visual Studio 2022.
3. Set an environment variable `VALHEIM_DIR` to the Valheim installation directory (the folder containing `valheim.exe`). Alternatively use `dotnet build -p:GameDir="C:\\...\\Valheim"`.
4. Build Release. Copy `bin/Release/netstandard2.1/ExtendedItemStack.dll` to `BepInEx/plugins`.
5. **Remove the old `BiggerItemStack_enhanced.dll` plugin before starting** to prevent both mods changing the same values.

`Jotunn.dll` is commonly in `BepInEx/plugins/Jotunn.dll`. If your mod manager has it in a nested directory, adjust its `HintPath` in the csproj. If your BepInEx package names Harmony differently, adjust `0Harmony.dll` similarly.

## Configuration (BepInEx ConfigurationManager compatible)

`BepInEx/config/saltyH.ExtendedItemStack.cfg`:

- `[Multiplier] ItemMaxStackMultiplier` (default `2`)
- `[Multiplier] ItemWeightMultiplier` (default `1`)
- `[Multiplier] PlayerWeightMultiplier` (default `1`)
- `[Safety] MaxStackSize` (default `65535`, permitted `1..65535`)

All four settings are flagged admin-only for Jötunn server synchronization. No optional hotkeys required.

**Formula:** adjusted stack = `min(MaxStackSize, 65535, floor(originalStack * multiplier))` for originally stackable items; otherwise the item retains its original max stack. Existing quantities are never silently truncated by this mod.

## Important safety / compatibility

- **65535 is an intentional safety ceiling** for compatibility with vanilla inventory stack serialization. This project does **not** implement >65535 stacks; doing that reliably needs a separate review of every persistence / network / crafting / UI path.
- The 50k plateau could be caused by `originalStack * multiplier`, another mod, or game logic. The supplied DLL explicitly describes a 65535 cap, not an identifiable 50000 cap.
- **Back up world/character saves before use**. Do not reduce stack ceilings below existing counts. Some vanilla inventory load routines clamp oversized stacks, and removing a stack mod can lose overflow.
- Install matching versions on all multiplayer clients and server. Jötunn syncs configuration but cannot replace the need for the mod on each client.
- Config changes refresh current item instances where discoverable and carried/chest inventories. Some offline, dropped, or separately owned items will only pick up new defaults when they are loaded. Test in a backup world.
- This is **source-only and uncompiled** in the supplied archive; the game and BepInEx assemblies are not present in this sandbox. It needs build verification against your installed Valheim/Jötunn and in-game tests. API changes in future versions may require small updates.
- This is newly authored code, not a redistribution/decompilation of the original DLL.
