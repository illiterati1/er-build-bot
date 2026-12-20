// Reads the player's build from eldenring.exe memory. Read-only; needs EAC off.
// Offsets verified 2026-12-19 on the current game version (see notes per field).
using System;
using System.Diagnostics;
using System.Text;

public class GameReader {
    const string GameDataManAob = "48 8B 05 ?? ?? ?? ?? 48 85 C0 74 05 48 8B 40 58 C3 C3";
    const string WorldChrManAob = "48 8B 05 ?? ?? ?? ?? 48 85 C0 74 0F 48 39 88";
    const int PlayerChrInsOff = 0x1E508; // [WorldChrMan] + this = player character; 0 at the main menu
    const string GaItemAob = "48 8B 0D ?? ?? ?? ?? 8B 84 24 ?? ?? ?? ?? 41 83 C9 FF 3D FF FF FF 0F";

    // PlayerGameData = [[GameDataMan] + 8]. Offsets from it:
    const int StatsOff = 0x3C;      // 8 x i32 Vig..Arc, base values (probe: all 99 on a 99-everything char)
    const int LevelOff = 0x68;      // i32 (probe: 713 = sum 792 - 79)
    const int NameOff = 0x9C;       // UTF-16, 16 chars max (probe: matches in-game name)
    const int ActiveLeftOff = 0x328, ActiveRightOff = 0x32C; // 0-2 (er-logger, 2026-11-22)
    const int HandlesOff = 0x340;   // GaItem handles, L1 R1 L2 R2 L3 R3 (er-logger)
    const int EquipIdsOff = 0x398;  // item IDs: L1 R1 L2 R2 L3 R3, arrow1 bolt1 arrow2 bolt2, 2 unk,
                                    // head chest arms legs, unk, 4 talismans (probe: matches equipment screen)
    const int AmmoIdx = 6, ArmorIdx = 12, TalismanIdx = 17;
    const int GreatRuneActiveOff = 0xFF;   // byte, 1 after a Rune Arc (probe: 0 -> 1 on activation)
    const int MagicDataPtrOff = 0x530;     // -> memorized spells at +0x10: (spell ID, -1) pairs, 8 bytes each
    const int MagicFirstOff = 0x10, MagicSlots = 14;
    const int GreatRuneOff = 0x5C0;        // item handle 0xB0000000 | goods ID; 0 when none (probe: unequip -> 0)
    const int TearsOff = 0x694;            // 2 x goods ID with 0x40000000 tag (probe: matched flask)
    const int PgdReadSize = 0x700;
    const int EquipIdCount = 21;

    Mem m;
    long gdm, gaitem, wcm; // static pointers (0 = not found yet)

    public BuildResult Read() {
        var r = new BuildResult();
        try { r.Status = TryRead(out r.Build, out r.Detail); }
        catch (Exception e) { r.Status = ReadStatus.NotRunning; r.Build = null; r.Detail = "read failed: " + e.Message; }
        return r;
    }

    void CloseMem() { if (m != null) m.Close(); m = null; }

    // The code may not be unpacked for a while after launch, so failed scans then don't mean "unsupported".
    static bool StartedRecently(Process p) {
        try { return (DateTime.Now - p.StartTime).TotalSeconds < 60; }
        catch (Exception) { return false; }
    }

    public ReadStatus TryRead(out Build build, out string detail) {
        build = null; detail = null;
        var ps = Process.GetProcessesByName("eldenring");
        if (ps.Length == 0) { CloseMem(); detail = "eldenring.exe not running"; return ReadStatus.NotRunning; }
        if (m == null || m.Pid != ps[0].Id) {
            CloseMem();
            gdm = gaitem = wcm = 0;
            try { m = Mem.Attach(); }
            catch (Exception e) { CloseMem(); detail = "can't open the game process (is EAC on?): " + e.Message; return ReadStatus.NotRunning; }
            if (m == null) { detail = "eldenring.exe not running"; return ReadStatus.NotRunning; }
        }
        // Not cached on failure: right after launch the code may not be unpacked yet.
        if (gdm == 0) { long a = m.Scan(GameDataManAob); if (a != 0) gdm = m.Rip(a, 3, 7); }
        if (gaitem == 0) { long a = m.Scan(GaItemAob); if (a != 0) gaitem = m.Rip(a, 3, 7); }
        if (wcm == 0) { long a = m.Scan(WorldChrManAob); if (a != 0) wcm = m.Rip(a, 3, 7); }
        if ((gdm == 0 || gaitem == 0 || wcm == 0) && StartedRecently(ps[0])) { detail = "game still starting"; return ReadStatus.NotRunning; }
        if (gdm == 0 || gaitem == 0 || wcm == 0) { detail = "memory patterns not found (game version changed?)"; return ReadStatus.Unsupported; }

        // At the main menu PlayerGameData still holds a default character (a level 9 Vagabond, found
        // 2026-12-19), which passes Validate; the player's character in the world only exists in game.
        long world = m.Ptr(wcm);
        if (world == 0 || m.Ptr(world + PlayerChrInsOff) == 0) { detail = "no player character in the world"; return ReadStatus.NoCharacter; }
        long pgd = m.Ptr(m.Ptr(gdm) + 8);
        if (pgd == 0) { detail = "no PlayerGameData"; return ReadStatus.NoCharacter; }
        var d = m.Read(pgd, PgdReadSize);
        if (d == null) { CloseMem(); detail = "PlayerGameData unreadable"; return ReadStatus.NoCharacter; }

        var b = new Build();
        for (int i = 0; i < 8; i++) b.Stats[i] = I(d, StatsOff + i * 4);
        b.Level = I(d, LevelOff);
        string why = b.Validate();
        if (why != null) { detail = why; return ReadStatus.NoCharacter; }

        var name = Encoding.Unicode.GetString(d, NameOff, 32);
        int z = name.IndexOf('\0'); b.Name = z >= 0 ? name.Substring(0, z) : name;
        b.ActiveLeft = Clamp(I(d, ActiveLeftOff)); b.ActiveRight = Clamp(I(d, ActiveRightOff));

        var ids = new int[EquipIdCount];
        for (int i = 0; i < EquipIdCount; i++) ids[i] = Id(I(d, EquipIdsOff + i * 4));
        for (int s = 0; s < 3; s++) {
            b.Left[s] = ids[s * 2]; b.Right[s] = ids[s * 2 + 1];
            b.LeftAsh[s] = AshOf((uint)I(d, HandlesOff + s * 8));
            b.RightAsh[s] = AshOf((uint)I(d, HandlesOff + s * 8 + 4));
        }
        for (int i = 0; i < 4; i++) {
            b.Ammo[i] = ids[AmmoIdx + i]; b.Armor[i] = ids[ArmorIdx + i]; b.Talismans[i] = ids[TalismanIdx + i];
        }
        b.Tears[0] = Id(I(d, TearsOff)); b.Tears[1] = Id(I(d, TearsOff + 4));
        uint rune = (uint)I(d, GreatRuneOff);
        b.GreatRune = (rune >> 28) == 0xB ? (int)(rune & 0x0FFFFFFF) : -1;
        b.GreatRuneActive = d[GreatRuneActiveOff] != 0;
        b.Spells = ReadSpells(BitConverter.ToInt64(d, MagicDataPtrOff));
        build = b;
        return ReadStatus.Ok;
    }

    int[] ReadSpells(long magic) {
        if (magic == 0) return new int[0];
        var raw = m.Read(magic + MagicFirstOff, MagicSlots * 8);
        if (raw == null) return new int[0];
        var ids = new System.Collections.Generic.List<int>();
        for (int i = 0; i < MagicSlots; i++) { int id = I(raw, i * 8); if (id > 0) ids.Add(id); }
        return ids.ToArray();
    }

    static int I(byte[] d, int off) { return BitConverter.ToInt32(d, off); }
    static int Clamp(int slot) { return slot < 0 || slot > 2 ? 0 : slot; }
    // Item IDs can carry a type in the top nibble; -1 / 0 mean empty.
    static int Id(int raw) { return raw <= 0 ? -1 : raw & 0x0FFFFFFF; }

    long Item(uint handle) {
        if (handle == 0 || handle == 0xFFFFFFFF) return 0;
        long table = m.Ptr(gaitem); if (table == 0) return 0;
        long obj = m.Ptr(table + 8 + (handle & 0xFFFF) * 8);
        return obj != 0 && (uint)m.I32(obj + 8) == handle ? obj : 0;
    }

    // EquipParamGem ID of the Ash of War on a weapon, or -1 for its own skill (or unknown).
    int AshOf(uint weaponHandle) {
        long w = Item(weaponHandle); if (w == 0) return -1;
        uint gem = (uint)m.I32(w + 0x28); if (gem == 0) return -1;
        long g = Item(gem); if (g == 0) return -1;
        return (int)((uint)m.I32(g + 0xC) & 0x0FFFFFFF);
    }
}
