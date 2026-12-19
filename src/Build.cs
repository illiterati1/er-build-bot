// One snapshot of the character's build, as read from game memory.
// Empty slots hold -1 or 0 (weapons also Unarmed, armor also the "naked" IDs).
public class Build {
    public const int Unarmed = 110000;
    public static readonly int[] NakedArmor = { 10000, 10100, 10200, 10300 };
    public static readonly string[] StatNames = { "Vig", "Mnd", "End", "Str", "Dex", "Int", "Fai", "Arc" };

    public string Name = "";
    public int Level;
    public int[] Stats = new int[8];          // Vig Mnd End Str Dex Int Fai Arc, base values
    public int[] Right = { -1, -1, -1 };      // weapon IDs per slot
    public int[] Left = { -1, -1, -1 };
    public int[] RightAsh = { -1, -1, -1 };   // EquipParamGem IDs; -1 = the weapon's own skill
    public int[] LeftAsh = { -1, -1, -1 };
    public int ActiveRight, ActiveLeft;       // 0-2
    public int[] Ammo = { -1, -1, -1, -1 };   // arrows 1, bolts 1, arrows 2, bolts 2
    public int[] Armor = { -1, -1, -1, -1 };  // head chest arms legs
    public int[] Talismans = { -1, -1, -1, -1 };
    public int[] Tears = { -1, -1 };
    public int[] Spells = new int[0];
    public int GreatRune = -1;
    public bool GreatRuneActive;

    /// <summary>null if this looks like a loaded character; else why not (title screen, loading).</summary>
    public string Validate() {
        if (Stats == null || Stats.Length != 8) return "stats missing";
        int sum = 0;
        foreach (int s in Stats) { if (s < 1 || s > 99) return "stat out of range: " + s; sum += s; }
        if (Level != sum - 79) return "level " + Level + " doesn't match stats (sum " + sum + ")";
        return null;
    }
}

/// <summary>Result of reading the build from the game.</summary>
public enum ReadStatus { Ok, NotRunning, NoCharacter, Unsupported }

public class BuildResult {
    public ReadStatus Status;
    public Build Build;      // set when Status == Ok
    public string Detail;    // console-only explanation
}
