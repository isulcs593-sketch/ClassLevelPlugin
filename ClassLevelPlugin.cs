using System.Reflection;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using TerrariaApi.Server;
using TShockAPI;
using TShockAPI.Hooks;
using YamlDotNet.Serialization;

namespace ClassLevel;

public enum PlayerClass { None, Melee, Ranger, Mage, Summoner, Omni }

public class PlayerData
{
    public string Class { get; set; } = "None";
    public int Level { get; set; } = 1;
    public int Exp { get; set; } = 0;

    public PlayerClass GetClass() =>
        Enum.TryParse<PlayerClass>(Class, true, out var c) ? c : PlayerClass.None;
}

// ===== Bonus per kelas (semua nilai dalam persen per level) =====
public class MeleeBonus
{
    public double DamagePerLevel { get; set; } = 0.5;   // bonus damage senjata melee
    public double CritPerLevel { get; set; } = 0.5;     // bonus peluang critical hit
    public double DefensePerLevel { get; set; } = 0.5;  // buff pertahanan: damage yang diterima berkurang
}

public class RangerBonus
{
    public double DamagePerLevel { get; set; } = 0.5;       // bonus damage senjata jarak jauh
    public double CritPerLevel { get; set; } = 0.5;         // bonus peluang critical hit
    public double AttackSpeedPerLevel { get; set; } = 0.5;  // bonus kecepatan serangan (peluang serangan ekstra)
}

public class MageBonus
{
    public double DamagePerLevel { get; set; } = 0.5;  // bonus magic damage
    public double CritPerLevel { get; set; } = 0.5;    // bonus critical hit magic
    public double ManaPerLevel { get; set; } = 0.5;    // buff mana: mana yang terpakai dikembalikan
}

// Omni: memakai bonus semua kelas sekaligus. Bonus damage dan critical mengikuti jenis senjata yang dipegang.
// Pertahanan (Melee), mana (Mage), kecepatan serangan (Ranger), kekuatan minion dan slot summon (Summoner) selalu aktif.
public class OmniBonus
{
    // Pengali semua bonus Omni. 1.0 = sama kuat dengan kelas biasa (Omni jadi lebih unggul karena punya semua bonus).
    // Kecilkan (mis. 0.6) agar Omni seimbang dengan kelas lain.
    public double EffectivenessMultiplier { get; set; } = 0.6;
}

public class SummonerBonus
{
    public double DamagePerLevel { get; set; } = 0.5;          // bonus summon damage (senjata summon)
    public double MinionPowerPerLevel { get; set; } = 0.5;     // bonus kekuatan minion (saat minion aktif)
    public double SummonAbilityPerLevel { get; set; } = 0.5;   // buff kemampuan summon (slot minion tambahan)
}

public class ClassLevelConfig
{
    // ===== Umum =====
    public int MaxLevel { get; set; } = 100;
    public bool ForceClassSelection { get; set; } = true;

    // Beri permission otomatis saat server start (default: classlevel.use, owner: classlevel.admin)
    public bool AutoGrantPermissions { get; set; } = true;
    public string PlayerGroup { get; set; } = "default";
    public string OwnerGroup { get; set; } = "owner";

    // ===== Kurva level =====
    // EXP untuk naik dari level L: Base + Linear*(L-1) + Quadratic*(L-1)^2
    // Default (mode sulit): level 1->2 = 80 EXP, total sampai level 100 sekitar 1,1 juta EXP.
    public double LevelBaseExp { get; set; } = 80;
    public double LevelLinearExp { get; set; } = 30;
    public double LevelQuadraticExp { get; set; } = 3;

    // ===== EXP monster =====
    // Pengali global semua EXP (0.5 = lebih sulit, 2 = lebih mudah)
    public double ExpMultiplier { get; set; } = 0.7;

    // Angka EXP yang muncul di atas kepala saat membunuh monster. {0} = jumlah EXP.
    public bool ShowExpPopup { get; set; } = true;
    public string ExpPopupFormat { get; set; } = "+{0} EXP";
    public bool ShowLevelUpPopup { get; set; } = true;

    // Tag kelas dan level di chat global. Token: {tag} {name} {text}; di ChatTagFormat: {class} {level}
    public bool EnableChatTag { get; set; } = true;
    public string ChatFormat { get; set; } = "[{tag}] <{name}>: {text}";
    public string ChatTagFormat { get; set; } = "{class} level {level}";
    public bool ColoredChatTag { get; set; } = true; // warna tag sesuai kelas
    // Jika true, EXP dibagi rata ke semua pemain yang ikut memukul. Jika false, semua dapat penuh.
    public bool SplitExpBetweenPlayers { get; set; } = false;

    // Rumus monster biasa: EXP = (nyawa * (1 + defense/20) * (1 + damage/150)) ^ ExpPower * ExpScale
    // Contoh (dengan ExpMultiplier 0.7): Slime 2 EXP, Zombie 2, Armored Skeleton ~9, musuh Solar Pillar ~50.
    public double ExpPower { get; set; } = 0.6;
    public double ExpScale { get; set; } = 0.25;
    public int MinExp { get; set; } = 2; // monster paling lemah (slime, zombie) memberi 2 EXP
    // Boss/mini boss yang tidak ada di daftar ExpOverrides memakai rumus x pengali ini
    public double UnlistedBossMultiplier { get; set; } = 4.0;

    // Penentu EXP khusus per NPC (nama NPCID atau angka ID). 0 = tidak memberi EXP.
    public Dictionary<string, int> ExpOverrides { get; set; } = DefaultOverrides();

    // ===== Bonus kelas =====
    public MeleeBonus Melee { get; set; } = new();
    public RangerBonus Ranger { get; set; } = new();
    public MageBonus Mage { get; set; } = new();
    public SummonerBonus Summoner { get; set; } = new();
    public OmniBonus Omni { get; set; } = new();

    // Tampilkan angka bonus damage (oranye) di atas monster yang kamu pukul
    public bool ShowBonusDamagePopup { get; set; } = true;
    // true = bonus hanya aktif jika senjata cocok dengan kelas. false = bonus aktif dengan senjata apa pun.
    public bool RequireMatchingWeapon { get; set; } = true;

    // Batas maksimal agar tidak kebal / mana tak terbatas
    public double MaxDefensePercent { get; set; } = 75;
    public double MaxManaRefundPercent { get; set; } = 75;
    // Ranger: serangan ekstra bernilai sekian kali damage serangan asli
    public double RapidShotDamageMultiplier { get; set; } = 0.6;
    // Summoner: poin kemampuan = level x SummonAbilityPerLevel.
    // Poin >= nilai pertama => buff Summoning (+1 minion), poin >= nilai kedua => buff Bewitched (+1 minion)
    public List<double> SummonSlotThresholds { get; set; } = new() { 10, 30 };

    private static Dictionary<string, int> DefaultOverrides() => new()
    {
        // --- Boss sebelum Hardmode ---
        ["KingSlime"] = 250,
        ["EyeofCthulhu"] = 450,
        ["EaterofWorldsHead"] = 650,   // diberikan sekali saat segmen terakhir mati
        ["BrainofCthulhu"] = 650,
        ["QueenBee"] = 750,
        ["Deerclops"] = 800,
        ["SkeletronHead"] = 1000,
        ["WallofFlesh"] = 2800,

        // --- Boss Hardmode ---
        ["QueenSlimeBoss"] = 2200,
        ["Retinazer"] = 1800,
        ["Spazmatism"] = 1800,
        ["TheDestroyer"] = 3600,
        ["SkeletronPrime"] = 4000,
        ["Plantera"] = 7000,
        ["Golem"] = 9000,
        ["DukeFishron"] = 9000,
        ["HallowBoss"] = 11000,        // Empress of Light
        ["CultistBoss"] = 8000,        // Lunatic Cultist
        ["LunarTowerSolar"] = 4000,
        ["LunarTowerVortex"] = 4000,
        ["LunarTowerNebula"] = 4000,
        ["LunarTowerStardust"] = 4000,
        ["MoonLordCore"] = 40000,
        ["MoonLordHead"] = 1500,
        ["MoonLordHand"] = 1500,

        // --- Mini boss & event ---
        ["DD2DarkMageT1"] = 500,
        ["DD2DarkMageT3"] = 1500,
        ["DD2OgreT2"] = 1200,
        ["DD2OgreT3"] = 2500,
        ["DD2Betsy"] = 5000,
        ["Mothron"] = 3500,
        ["PirateShip"] = 4500,         // Flying Dutchman
        ["MartianSaucerCore"] = 5000,
        ["MourningWood"] = 2500,
        ["Pumpking"] = 6000,
        ["Everscream"] = 2500,
        ["IceQueen"] = 6000,
        ["SantaNK1"] = 3500,
        ["Paladin"] = 2000,
        ["Mimic"] = 600,
        ["BigMimicCorruption"] = 2000,
        ["BigMimicCrimson"] = 2000,
        ["BigMimicHallow"] = 2000,
        ["WyvernHead"] = 600,
        ["BloodNautilus"] = 2500,      // Dreadnautilus
        ["DungeonGuardian"] = 3000,

        // --- Bagian boss (tidak memberi EXP sendiri) ---
        ["SkeletronHand"] = 0,
        ["WallofFleshEye"] = 0,
        ["PrimeCannon"] = 0,
        ["PrimeSaw"] = 0,
        ["PrimeVice"] = 0,
        ["PrimeLaser"] = 0,
        ["GolemHead"] = 0,
        ["GolemHeadFree"] = 0,
        ["GolemFistLeft"] = 0,
        ["GolemFistRight"] = 0,
        ["PlanterasTentacle"] = 0,
        ["PlanterasHook"] = 0,
    };

    public const string FileName = "ClassLevel.yml";

    private const string Header =
        "# ClassLevel - pengaturan plugin. Ubah lalu jalankan /classadmin reload.\n" +
        "# ExpOverrides: \"NamaNPC\": exp (nama NPCID atau angka ID). Isi 0 = tidak memberi EXP.\n\n";

    public static ClassLevelConfig Load(string path)
    {
        var deserializer = new DeserializerBuilder().IgnoreUnmatchedProperties().Build();
        var serializer = new SerializerBuilder().Build();
        ClassLevelConfig cfg = new();
        try
        {
            if (File.Exists(path))
            {
                cfg = deserializer.Deserialize<ClassLevelConfig>(File.ReadAllText(path)) ?? new();
            }
            else
            {
                // Migrasi otomatis dari ClassLevel.json versi sebelumnya (jika ada)
                var legacy = Path.ChangeExtension(path, ".json");
                if (File.Exists(legacy))
                    cfg = JsonSerializer.Deserialize<ClassLevelConfig>(File.ReadAllText(legacy)) ?? new();
                File.WriteAllText(path, Header + serializer.Serialize(cfg));
            }
        }
        catch (Exception ex)
        {
            TShock.Log.ConsoleError($"[ClassLevel] Gagal membaca config: {ex.Message}");
        }
        return cfg;
    }
}

[ApiVersion(2, 1)]
public class ClassLevelPlugin : TerrariaPlugin
{
    public const string PermUse = "classlevel.use";
    public const string PermAdmin = "classlevel.admin";

    public override string Name => "ClassLevel";
    public override string Author => "Claude";
    public override string Description => "Pilih kelas (Melee/Ranger/Mage/Summoner), EXP, level 1-100, dan bonus kelas.";
    public override Version Version => new(1, 4, 0);

    private ClassLevelConfig _cfg = new();
    private Dictionary<int, int> _overrides = new();
    private Dictionary<string, PlayerData> _data = new();
    private readonly object _lock = new();
    private string _dataPath = "";
    private int _frame;
    private int _seconds;

    // Pelacak per pemain untuk bonus pertahanan (Melee) dan mana (Mage)
    private readonly int[] _lastLife = new int[256];
    private readonly int[] _lastMana = new int[256];
    private readonly double[] _defensePool = new double[256];
    private readonly double[] _manaPool = new double[256];

    // Data diagnosis untuk /classdebug
    private readonly int[] _dbgStrikes = new int[256];
    private readonly int[] _dbgBonus = new int[256];
    private readonly int[] _dbgLastBase = new int[256];
    private readonly int[] _dbgLastExtra = new int[256];
    private bool _trackErrorLogged;

    public ClassLevelPlugin(Main game) : base(game) { }

    public override void Initialize()
    {
        _cfg = ClassLevelConfig.Load(Path.Combine(TShock.SavePath, ClassLevelConfig.FileName));
        ResolveOverrides();
        _dataPath = Path.Combine(TShock.SavePath, "ClassLevelPlayers.json");
        LoadData();

        ServerApi.Hooks.NpcKilled.Register(this, OnNpcKilled);
        ServerApi.Hooks.GameUpdate.Register(this, OnGameUpdate);
        ServerApi.Hooks.ServerLeave.Register(this, OnLeave);
        ServerApi.Hooks.GamePostInitialize.Register(this, OnPostInitialize);
        PlayerHooks.PlayerPostLogin += OnPostLogin;
        PlayerHooks.PlayerChat += OnPlayerChat;
        GetDataHandlers.NPCStrike += OnNpcStrike;

        Commands.ChatCommands.Add(new Command(PermUse, CmdClass, "class", "kelas"));
        Commands.ChatCommands.Add(new Command(PermUse, CmdExp, "exp", "level"));
        Commands.ChatCommands.Add(new Command(PermAdmin, CmdAdmin, "classadmin"));
        Commands.ChatCommands.Add(new Command(PermUse, CmdDebug, "classdebug"));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ServerApi.Hooks.NpcKilled.Deregister(this, OnNpcKilled);
            ServerApi.Hooks.GameUpdate.Deregister(this, OnGameUpdate);
            ServerApi.Hooks.ServerLeave.Deregister(this, OnLeave);
            ServerApi.Hooks.GamePostInitialize.Deregister(this, OnPostInitialize);
            PlayerHooks.PlayerPostLogin -= OnPostLogin;
            PlayerHooks.PlayerChat -= OnPlayerChat;
            GetDataHandlers.NPCStrike -= OnNpcStrike;
            SaveData();
        }
        base.Dispose(disposing);
    }

    // ---------- Permission ----------

    private void OnPostInitialize(EventArgs args)
    {
        if (!_cfg.AutoGrantPermissions) return;
        Grant(_cfg.PlayerGroup, PermUse);
        Grant(_cfg.OwnerGroup, PermUse);
        Grant(_cfg.OwnerGroup, PermAdmin);
    }

    private static void Grant(string group, string perm)
    {
        try
        {
            var g = TShock.Groups.GetGroupByName(group);
            if (g == null)
            {
                TShock.Log.ConsoleInfo($"[ClassLevel] Grup '{group}' tidak ada, lewati permission {perm}.");
                return;
            }
            if (g.HasPermission(perm)) return;
            TShock.Groups.AddPermissions(group, new List<string> { perm });
            TShock.Log.ConsoleInfo($"[ClassLevel] Permission {perm} diberikan ke grup '{group}'.");
        }
        catch (Exception ex)
        {
            TShock.Log.ConsoleError($"[ClassLevel] Gagal memberi {perm} ke '{group}': {ex.Message}");
        }
    }

    // ---------- Data ----------

    private void ResolveOverrides()
    {
        _overrides = new();
        foreach (var (key, exp) in _cfg.ExpOverrides)
        {
            int? id = ResolveNpcId(key);
            if (id == null)
                TShock.Log.ConsoleError($"[ClassLevel] ExpOverrides: NPC '{key}' tidak dikenal, dilewati.");
            else
                _overrides[id.Value] = Math.Max(0, exp);
        }
    }

    private static int? ResolveNpcId(string key)
    {
        if (int.TryParse(key, out var id)) return id;
        var f = typeof(NPCID).GetField(key, BindingFlags.Public | BindingFlags.Static);
        if (f == null) return null;
        var val = f.GetRawConstantValue() ?? f.GetValue(null);
        return val == null ? null : Convert.ToInt32(val);
    }

    private void LoadData()
    {
        try
        {
            if (File.Exists(_dataPath))
                _data = JsonSerializer.Deserialize<Dictionary<string, PlayerData>>(File.ReadAllText(_dataPath)) ?? new();
        }
        catch (Exception ex)
        {
            TShock.Log.ConsoleError($"[ClassLevel] Gagal membaca data pemain: {ex.Message}");
        }
    }

    private void SaveData()
    {
        try
        {
            lock (_lock)
                File.WriteAllText(_dataPath, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            TShock.Log.ConsoleError($"[ClassLevel] Gagal menyimpan data: {ex.Message}");
        }
    }

    private bool TryGet(TSPlayer? p, out PlayerData data)
    {
        data = null!;
        if (p == null || !p.IsLoggedIn || p.Account == null) return false;
        lock (_lock)
        {
            if (!_data.TryGetValue(p.Account.Name, out data!))
            {
                data = new PlayerData();
                _data[p.Account.Name] = data;
            }
        }
        return true;
    }

    // ---------- Rumus EXP ----------

    public int ExpNeeded(int level)
    {
        int n = level - 1;
        return (int)Math.Max(1, Math.Round(_cfg.LevelBaseExp + _cfg.LevelLinearExp * n + _cfg.LevelQuadraticExp * n * n));
    }

    private static bool IsEater(int type) =>
        type == NPCID.EaterofWorldsHead || type == NPCID.EaterofWorldsBody || type == NPCID.EaterofWorldsTail;

    // Mengembalikan EXP untuk NPC yang mati (0 = tidak memberi EXP)
    private int ComputeExp(NPC npc)
    {
        if (npc.friendly || npc.townNPC || npc.SpawnedFromStatue || npc.catchItem > 0) return 0;
        if (npc.type == NPCID.TargetDummy || npc.lifeMax <= 5) return 0;
        if (npc.realLife >= 0) return 0; // segmen cacing selain kepala: nyawa dibagi, jangan dihitung berkali-kali

        // Eater of Worlds: tiap segmen punya nyawa sendiri, EXP hanya saat segmen terakhir mati
        if (IsEater(npc.type))
        {
            bool others = Main.npc.Any(n => n != null && n.active && n.whoAmI != npc.whoAmI && IsEater(n.type));
            if (others) return 0;
            return _overrides.TryGetValue(NPCID.EaterofWorldsHead, out var eow)
                ? eow : FormulaExp(npc, true);
        }

        if (_overrides.TryGetValue(npc.type, out var fixedExp)) return fixedExp;
        return FormulaExp(npc, npc.boss);
    }

    private int FormulaExp(NPC npc, bool boss)
    {
        double power = npc.lifeMax * (1 + npc.defense / 20.0) * (1 + npc.damage / 150.0);
        double exp = Math.Pow(power, _cfg.ExpPower) * _cfg.ExpScale;
        if (boss) exp *= _cfg.UnlistedBossMultiplier;
        return (int)Math.Max(_cfg.MinExp, Math.Round(exp));
    }

    // ---------- Rumus bonus kelas (semua dalam persen) ----------

    private double DamagePct(PlayerClass c, int level) => level * c switch
    {
        PlayerClass.Melee => _cfg.Melee.DamagePerLevel,
        PlayerClass.Ranger => _cfg.Ranger.DamagePerLevel,
        PlayerClass.Mage => _cfg.Mage.DamagePerLevel,
        PlayerClass.Summoner => _cfg.Summoner.DamagePerLevel,
        _ => 0
    };

    private double CritPct(PlayerClass c, int level) => level * c switch
    {
        PlayerClass.Melee => _cfg.Melee.CritPerLevel,
        PlayerClass.Ranger => _cfg.Ranger.CritPerLevel,
        PlayerClass.Mage => _cfg.Mage.CritPerLevel,
        _ => 0
    };

    // Pengali efektivitas: 1.0 untuk kelas biasa, nilai Omni.EffectivenessMultiplier untuk Omni
    private double Mult(PlayerClass c) => c == PlayerClass.Omni ? _cfg.Omni.EffectivenessMultiplier : 1.0;

    private double DefensePct(int level, double mult = 1.0) =>
        Math.Min(_cfg.MaxDefensePercent, level * _cfg.Melee.DefensePerLevel * mult);

    private double AttackSpeedPct(int level, double mult = 1.0) => level * _cfg.Ranger.AttackSpeedPerLevel * mult;

    private double ManaRefundPct(int level, double mult = 1.0) =>
        Math.Min(_cfg.MaxManaRefundPercent, level * _cfg.Mage.ManaPerLevel * mult);

    private double MinionPowerPct(int level, double mult = 1.0) => level * _cfg.Summoner.MinionPowerPerLevel * mult;

    private double SummonPoints(int level, double mult = 1.0) => level * _cfg.Summoner.SummonAbilityPerLevel * mult;

    private int SummonSlots(int level, double mult = 1.0)
    {
        double pts = SummonPoints(level, mult);
        int n = 0;
        for (int i = 0; i < _cfg.SummonSlotThresholds.Count && i < 2; i++)
            if (pts >= _cfg.SummonSlotThresholds[i]) n++;
        return n;
    }

    // Jenis kelas dari senjata yang dipegang (None jika bukan senjata)
    private static PlayerClass WeaponClassOf(Item? item)
    {
        if (item == null || item.IsAir || item.damage <= 0) return PlayerClass.None;
        if (item.summon || item.sentry) return PlayerClass.Summoner;
        if (item.magic) return PlayerClass.Mage;
        if (item.ranged) return PlayerClass.Ranger;
        if (item.melee) return PlayerClass.Melee;
        return PlayerClass.None;
    }

    private static bool WeaponMatches(Item? item, PlayerClass c)
    {
        if (item == null || item.IsAir || item.damage <= 0) return false;
        return c switch
        {
            PlayerClass.Melee => item.melee,
            PlayerClass.Ranger => item.ranged,
            PlayerClass.Mage => item.magic,
            PlayerClass.Summoner => item.summon || item.sentry,
            PlayerClass.Omni => WeaponClassOf(item) != PlayerClass.None, // Omni: semua jenis senjata cocok
            _ => false
        };
    }

    private static bool HasActiveMinion(int playerIndex)
    {
        for (int i = 0; i < Main.maxProjectiles; i++)
        {
            var pr = Main.projectile[i];
            if (pr != null && pr.active && pr.owner == playerIndex && pr.minion) return true;
        }
        return false;
    }

    // Ringkasan bonus untuk /exp
    private IEnumerable<string> BonusLines(PlayerClass c, int lvl)
    {
        switch (c)
        {
            case PlayerClass.Melee:
                yield return $"Damage melee +{DamagePct(c, lvl):0.#}% | Critical +{CritPct(c, lvl):0.#}%";
                yield return $"Pertahanan: damage diterima -{DefensePct(lvl):0.#}%";
                break;
            case PlayerClass.Ranger:
                yield return $"Damage jarak jauh +{DamagePct(c, lvl):0.#}% | Critical +{CritPct(c, lvl):0.#}%";
                yield return $"Kecepatan serangan: peluang serangan ekstra {AttackSpeedPct(lvl):0.#}%";
                break;
            case PlayerClass.Mage:
                yield return $"Magic damage +{DamagePct(c, lvl):0.#}% | Critical magic +{CritPct(c, lvl):0.#}%";
                yield return $"Buff mana: {ManaRefundPct(lvl):0.#}% mana terpakai dikembalikan";
                break;
            case PlayerClass.Summoner:
                yield return $"Summon damage +{DamagePct(c, lvl):0.#}% | Kekuatan minion +{MinionPowerPct(lvl):0.#}%";
                yield return $"Kemampuan summon: +{SummonSlots(lvl)} slot minion ({SummonPoints(lvl):0.#} poin)";
                break;
            case PlayerClass.Omni:
            {
                double m = _cfg.Omni.EffectivenessMultiplier;
                yield return $"Omni (efektivitas {m * 100:0.#}%): bonus damage dan critical mengikuti senjata yang kamu pegang";
                yield return $"Melee: damage +{DamagePct(PlayerClass.Melee, lvl) * m:0.#}% | critical +{CritPct(PlayerClass.Melee, lvl) * m:0.#}% | pertahanan -{DefensePct(lvl, m):0.#}% damage diterima";
                yield return $"Ranger: damage +{DamagePct(PlayerClass.Ranger, lvl) * m:0.#}% | critical +{CritPct(PlayerClass.Ranger, lvl) * m:0.#}% | serangan ekstra {AttackSpeedPct(lvl, m):0.#}%";
                yield return $"Mage: damage +{DamagePct(PlayerClass.Mage, lvl) * m:0.#}% | critical +{CritPct(PlayerClass.Mage, lvl) * m:0.#}% | mana kembali {ManaRefundPct(lvl, m):0.#}%";
                yield return $"Summoner: damage +{DamagePct(PlayerClass.Summoner, lvl) * m:0.#}% | minion +{MinionPowerPct(lvl, m):0.#}% | +{SummonSlots(lvl, m)} slot minion ({SummonPoints(lvl, m):0.#} poin)";
                break;
            }
        }
    }

    // ---------- Hook ----------

    private void OnPostLogin(PlayerPostLoginEventArgs args)
    {
        var p = args.Player;
        if (!TryGet(p, out var d)) return;

        if (d.GetClass() == PlayerClass.None)
        {
            p.SendInfoMessage("Selamat datang! Pilih kelas kamu dulu dengan perintah:");
            p.SendInfoMessage("/class melee | /class ranger | /class mage | /class summoner | /class omni");
        }
        else
        {
            p.SendSuccessMessage($"Kelas: {d.Class} | Level {d.Level} | EXP {d.Exp}/{ExpNeeded(d.Level)}");
        }
    }

    private static string ClassColor(PlayerClass c) => c switch
    {
        PlayerClass.Melee => "FF6B6B",
        PlayerClass.Ranger => "6BFF8A",
        PlayerClass.Mage => "6BA8FF",
        PlayerClass.Summoner => "C58BFF",
        PlayerClass.Omni => "FFD93D",
        _ => "FFFFFF"
    };

    // Chat global: [Melee level 22] <Raphael>: hai
    private void OnPlayerChat(PlayerChatEventArgs e)
    {
        if (!_cfg.EnableChatTag) return;
        var p = e.Player;
        if (p == null || !TryGet(p, out var d)) return;
        var cls = d.GetClass();
        if (cls == PlayerClass.None) return; // belum pilih kelas: chat biasa

        string tag = _cfg.ChatTagFormat
            .Replace("{class}", d.Class)
            .Replace("{level}", d.Level.ToString());
        if (_cfg.ColoredChatTag)
            tag = $"[c/{ClassColor(cls)}:{tag}]";

        string text = _cfg.ChatFormat
            .Replace("{tag}", tag)
            .Replace("{name}", p.Name)
            .Replace("{text}", e.RawText);

        e.Handled = true; // batalkan format bawaan TShock, kirim format kita
        TShock.Utils.Broadcast(text, p.Group.R, p.Group.G, p.Group.B);
    }

    private void OnLeave(LeaveEventArgs args)
    {
        int i = args.Who;
        if (i >= 0 && i < 256)
        {
            _lastLife[i] = 0; _lastMana[i] = 0; _defensePool[i] = 0; _manaPool[i] = 0;
        }
        SaveData();
    }

    private void OnNpcKilled(NpcKilledEventArgs args)
    {
        var npc = args.npc;
        if (npc == null) return;

        int baseExp = ComputeExp(npc);
        if (baseExp <= 0) return;

        var rewarded = new HashSet<int>();
        for (int i = 0; i < Main.maxPlayers; i++)
            if (npc.playerInteraction[i]) rewarded.Add(i);
        if (npc.lastInteraction >= 0 && npc.lastInteraction < Main.maxPlayers)
            rewarded.Add(npc.lastInteraction);

        // hanya hitung pemain yang valid dan sudah punya kelas
        var eligible = new List<(TSPlayer P, PlayerData D)>();
        foreach (var idx in rewarded)
        {
            var p = TShock.Players[idx];
            if (p == null || !p.Active || !TryGet(p, out var d)) continue;
            if (d.GetClass() == PlayerClass.None) continue;
            eligible.Add((p, d));
        }
        if (eligible.Count == 0) return;

        double total = baseExp * _cfg.ExpMultiplier;
        if (_cfg.SplitExpBetweenPlayers) total /= eligible.Count;
        int exp = (int)Math.Max(1, Math.Round(total));

        foreach (var (p, d) in eligible)
            GiveExp(p, d, exp);
    }

    private void OnNpcStrike(object? sender, GetDataHandlers.NPCStrikeEventArgs e)
    {
        try { HandleStrike(e); }
        catch (Exception ex) { TShock.Log.ConsoleError($"[ClassLevel] Error bonus serangan: {ex}"); }
    }

    private void HandleStrike(GetDataHandlers.NPCStrikeEventArgs e)
    {
        if (e.Handled) return;
        var p = e.Player;
        if (!TryGet(p, out var d)) return;
        var cls = d.GetClass();
        if (cls == PlayerClass.None) return;
        _dbgStrikes[p.Index]++;

        int npcId = e.ID;
        if (npcId < 0 || npcId >= Main.maxNPCs) return;
        var npc = Main.npc[npcId];
        if (!npc.active || npc.friendly || npc.townNPC || npc.life <= 0 || npc.dontTakeDamage) return;

        var held = p.TPlayer.inventory[p.TPlayer.selectedItem];
        // Kelas bonus yang dipakai untuk pukulan ini: kelas pemain, atau (untuk Omni) jenis senjata yang dipegang
        var bonusCls = cls == PlayerClass.Omni ? WeaponClassOf(held) : cls;
        double mult = Mult(cls);
        bool weaponOk = bonusCls != PlayerClass.None &&
                        (!_cfg.RequireMatchingWeapon || WeaponMatches(held, bonusCls));

        // Cadangan: kalau damage dari paket tidak masuk akal, pakai damage senjata yang dipegang
        double baseDmg = (e.Damage > 0 && e.Damage < 30000) ? e.Damage : Math.Max(1, held?.damage ?? 1);
        double extra = 0;
        bool wasCrit = Convert.ToInt32(e.Critical) != 0;

        // 1) Bonus damage kelas (hanya jika senjata cocok dengan kelas)
        if (weaponOk)
            extra += baseDmg * DamagePct(bonusCls, d.Level) * mult / 100.0;

        // 2) Bonus critical: kalau hit bukan crit, ada peluang jadi "crit" (+100% damage dasar)
        if (weaponOk && !wasCrit && bonusCls != PlayerClass.Summoner &&
            Random.Shared.NextDouble() < CritPct(bonusCls, d.Level) * mult / 100.0)
            extra += baseDmg;

        // 3) Bonus khusus kelas
        if (bonusCls == PlayerClass.Ranger && weaponOk &&
            Random.Shared.NextDouble() < AttackSpeedPct(d.Level, mult) / 100.0)
            extra += baseDmg * _cfg.RapidShotDamageMultiplier; // serangan ekstra (kecepatan serangan)

        // Kekuatan minion: Summoner dan Omni, selama ada minion yang hidup
        if ((cls == PlayerClass.Summoner || cls == PlayerClass.Omni) && HasActiveMinion(p.Index))
            extra += baseDmg * MinionPowerPct(d.Level, mult) / 100.0;

        int extraInt = (int)extra;
        if (extraInt < 1) return;

        // Pastikan kill credit tetap ke pemain ini
        npc.lastInteraction = p.Index;
        npc.playerInteraction[p.Index] = true;
        npc.life -= extraInt;
        if (npc.life <= 0)
        {
            npc.life = 0;
            npc.checkDead();
        }
        TSPlayer.All.SendData(PacketTypes.NpcUpdate, "", npcId);

        _dbgBonus[p.Index]++;
        _dbgLastBase[p.Index] = (int)baseDmg;
        _dbgLastExtra[p.Index] = extraInt;
        if (_cfg.ShowBonusDamagePopup)
            PopupAt(p, $"+{extraInt}", Color.Orange, npc.Center.X, npc.Center.Y - npc.height / 2f - 16f);
    }

    // Dipanggil tiap frame: pertahanan Melee (kembalikan sebagian nyawa) dan mana Mage (kembalikan sebagian mana)
    private void TrackDefenseAndMana()
    {
        foreach (var p in TShock.Players)
        {
            if (p == null || !p.Active) continue;
            int i = p.Index;
            var pl = p.TPlayer;
            int life = pl.statLife;
            int mana = pl.statMana;

            if (TryGet(p, out var d))
            {
                var cls = d.GetClass();

                // Melee: damage yang diterima dikurangi dengan menyembuhkan sebagian nyawa yang hilang
                if ((cls == PlayerClass.Melee || cls == PlayerClass.Omni) && !pl.dead && life > 0 && _lastLife[i] > 0)
                {
                    int lost = _lastLife[i] - life;
                    if (lost > 0)
                    {
                        _defensePool[i] += lost * DefensePct(d.Level, Mult(cls)) / 100.0;
                        int back = (int)_defensePool[i];
                        if (back >= 1)
                        {
                            _defensePool[i] -= back;
                            p.Heal(back);
                        }
                    }
                }

                // Mage: sebagian mana yang terpakai dikembalikan lewat Mana Star (tiap 100 mana)
                if ((cls == PlayerClass.Mage || cls == PlayerClass.Omni) && !pl.dead && _lastMana[i] > 0)
                {
                    int spent = _lastMana[i] - mana;
                    if (spent > 0)
                    {
                        _manaPool[i] += spent * ManaRefundPct(d.Level, Mult(cls)) / 100.0;
                        int stars = (int)(_manaPool[i] / 100.0);
                        if (stars >= 1)
                        {
                            stars = Math.Min(stars, 5);
                            _manaPool[i] -= stars * 100.0;
                            p.GiveItem(ItemID.Star, stars);
                        }
                    }
                }
            }

            _lastLife[i] = life;
            _lastMana[i] = mana;
        }
    }

    private void OnGameUpdate(EventArgs args)
    {
        try { TrackDefenseAndMana(); }
        catch (Exception ex)
        {
            if (!_trackErrorLogged)
            {
                _trackErrorLogged = true;
                TShock.Log.ConsoleError($"[ClassLevel] Error pelacak pertahanan/mana: {ex}");
            }
        }

        if (++_frame < 60) return;
        _frame = 0;
        _seconds++;

        foreach (var p in TShock.Players)
        {
            if (p == null || !p.Active || !TryGet(p, out var d)) continue;
            var cls = d.GetClass();

            if (cls == PlayerClass.None)
            {
                if (_cfg.ForceClassSelection)
                {
                    p.SetBuff(BuffID.Frozen, 120); // tahan sampai pilih kelas
                    if (_seconds % 5 == 0)
                        p.SendWarningMessage("Pilih kelas dulu: /class melee | ranger | mage | summoner | omni");
                }
                continue;
            }

            // Summoner: kemampuan summon = buff slot minion tambahan
            if ((cls == PlayerClass.Summoner || cls == PlayerClass.Omni) && _seconds % 3 == 0)
            {
                try
                {
                    int slots = SummonSlots(d.Level, Mult(cls));
                    if (slots >= 1) p.SetBuff(BuffID.Summoning, 600, true);
                    if (slots >= 2) p.SetBuff(BuffID.Bewitched, 600, true);
                }
                catch (Exception ex)
                {
                    TShock.Log.ConsoleError($"[ClassLevel] Error buff summoner: {ex}");
                }
            }
        }

        if (_seconds % 60 == 0) SaveData();
    }

    // ---------- EXP & Level ----------

    // Teks melayang di atas kepala pemain (hanya terlihat oleh pemain itu)
    private static void Popup(TSPlayer p, string text, Color color, float extraUp)
    {
        // Paket 119 = combat text berupa teks (paket 81 hanya menampilkan angka, makanya sebelumnya muncul "0")
        p.SendData((PacketTypes)119, text, (int)color.PackedValue, p.X, p.Y - 48 - extraUp);
    }

    // Teks melayang di posisi tertentu (mis. di atas monster)
    private static void PopupAt(TSPlayer p, string text, Color color, float x, float y)
    {
        p.SendData((PacketTypes)119, text, (int)color.PackedValue, x, y);
    }

    private void GiveExp(TSPlayer p, PlayerData d, int amount)
    {
        if (d.Level >= _cfg.MaxLevel) return;
        d.Exp += amount;
        if (_cfg.ShowExpPopup)
            Popup(p, string.Format(_cfg.ExpPopupFormat, amount), Color.LimeGreen, 0);

        while (d.Level < _cfg.MaxLevel && d.Exp >= ExpNeeded(d.Level))
        {
            d.Exp -= ExpNeeded(d.Level);
            d.Level++;
            p.SendMessage($"Selamat! Anda naik ke Level {d.Level}!", Color.Gold);
            if (_cfg.ShowLevelUpPopup)
                Popup(p, $"LEVEL {d.Level}!", Color.Gold, 28);
        }
        if (d.Level >= _cfg.MaxLevel) d.Exp = 0;
    }

    // ---------- Perintah ----------

    private void CmdClass(CommandArgs a)
    {
        var p = a.Player;
        if (!TryGet(p, out var d)) { p.SendErrorMessage("Login dulu."); return; }

        if (a.Parameters.Count == 0)
        {
            if (d.GetClass() == PlayerClass.None)
                p.SendInfoMessage("Pilih: /class melee | ranger | mage | summoner | omni");
            else
                p.SendInfoMessage($"Kelas: {d.Class} | Level {d.Level}/{_cfg.MaxLevel} | EXP {d.Exp}/{ExpNeeded(d.Level)}");
            return;
        }

        if (d.GetClass() != PlayerClass.None)
        {
            p.SendErrorMessage($"Kamu sudah memilih kelas {d.Class}. Minta admin untuk reset.");
            return;
        }

        var name = a.Parameters[0].ToLowerInvariant();
        PlayerClass? chosen = name switch
        {
            "melee" or "mele" => PlayerClass.Melee,
            "ranger" => PlayerClass.Ranger,
            "mage" => PlayerClass.Mage,
            "summoner" => PlayerClass.Summoner,
            "omni" or "omni-class" or "omniclass" => PlayerClass.Omni,
            _ => null
        };
        if (chosen == null)
        {
            p.SendErrorMessage("Kelas tidak dikenal. Pilih: melee, ranger, mage, summoner, omni.");
            return;
        }

        d.Class = chosen.Value.ToString();
        p.SetBuff(BuffID.Frozen, 1); // lepas freeze
        p.SendSuccessMessage($"Kamu sekarang seorang {d.Class}! Bunuh monster untuk mendapat EXP.");
        SaveData();
    }

    private void CmdExp(CommandArgs a)
    {
        if (!TryGet(a.Player, out var d)) { a.Player.SendErrorMessage("Login dulu."); return; }
        if (d.GetClass() == PlayerClass.None) { a.Player.SendInfoMessage("Belum memilih kelas. /class"); return; }
        var cls = d.GetClass();
        a.Player.SendInfoMessage($"[{d.Class}] Level {d.Level}/{_cfg.MaxLevel} | EXP {d.Exp}/{ExpNeeded(d.Level)}");
        foreach (var line in BonusLines(cls, d.Level))
            a.Player.SendInfoMessage(line);
    }

    private static bool PlayerHasBuff(TSPlayer p, int buffId)
    {
        var types = p.TPlayer.buffType;
        for (int i = 0; i < types.Length; i++)
            if (types[i] == buffId) return true;
        return false;
    }

    // /classdebug: periksa apakah bonus terdeteksi dan diterapkan
    private void CmdDebug(CommandArgs a)
    {
        var p = a.Player;
        if (!TryGet(p, out var d)) { p.SendErrorMessage("Login dulu."); return; }
        var cls = d.GetClass();
        var held = p.TPlayer.inventory[p.TPlayer.selectedItem];
        int i = p.Index;

        p.SendInfoMessage($"[Debug] Plugin v{Version} | Kelas {d.Class} | Level {d.Level}");
        p.SendInfoMessage($"[Debug] Senjata: {held?.Name} dmg={held?.damage} melee={held?.melee} ranged={held?.ranged} magic={held?.magic} summon={held?.summon} sentry={held?.sentry}");
        p.SendInfoMessage($"[Debug] Senjata cocok dengan kelas: {WeaponMatches(held, cls)} | RequireMatchingWeapon: {_cfg.RequireMatchingWeapon}");
        p.SendInfoMessage($"[Debug] Hit terdeteksi: {_dbgStrikes[i]} | bonus diterapkan: {_dbgBonus[i]} | bonus terakhir: +{_dbgLastExtra[i]} (dari damage {_dbgLastBase[i]})");
        if (cls == PlayerClass.Omni)
            p.SendInfoMessage($"[Debug] Omni: jenis senjata terdeteksi = {WeaponClassOf(held)} | efektivitas {Mult(cls) * 100:0.#}%");
        if (cls == PlayerClass.Summoner || cls == PlayerClass.Omni)
            p.SendInfoMessage($"[Debug] Poin summon {SummonPoints(d.Level, Mult(cls)):0.#} => slot {SummonSlots(d.Level, Mult(cls))} | buff Summoning aktif: {PlayerHasBuff(p, BuffID.Summoning)} | Bewitched aktif: {PlayerHasBuff(p, BuffID.Bewitched)}");
    }

    // /classadmin setlevel <pemain> <level> | reset <pemain> | setclass <pemain> <kelas> | reload
    private void CmdAdmin(CommandArgs a)
    {
        if (a.Parameters.Count == 1 && a.Parameters[0].Equals("reload", StringComparison.OrdinalIgnoreCase))
        {
            _cfg = ClassLevelConfig.Load(Path.Combine(TShock.SavePath, ClassLevelConfig.FileName));
            ResolveOverrides();
            a.Player.SendSuccessMessage("Config ClassLevel dimuat ulang.");
            return;
        }

        if (a.Parameters.Count < 2)
        {
            a.Player.SendErrorMessage("Pakai: /classadmin reload | setlevel <pemain> <level> | reset <pemain> | setclass <pemain> <kelas>");
            return;
        }
        var sub = a.Parameters[0].ToLowerInvariant();
        var found = TSPlayer.FindByNameOrID(a.Parameters[1]);
        if (found.Count != 1) { a.Player.SendErrorMessage("Pemain tidak ditemukan / ambigu."); return; }
        var target = found[0];
        if (!TryGet(target, out var d)) { a.Player.SendErrorMessage("Pemain belum login."); return; }

        switch (sub)
        {
            case "setlevel" when a.Parameters.Count >= 3 && int.TryParse(a.Parameters[2], out var lvl):
                d.Level = Math.Clamp(lvl, 1, _cfg.MaxLevel);
                d.Exp = 0;
                a.Player.SendSuccessMessage($"Level {target.Name} = {d.Level}");
                break;
            case "reset":
                d.Class = "None"; d.Level = 1; d.Exp = 0;
                a.Player.SendSuccessMessage($"{target.Name} direset.");
                target.SendInfoMessage("Datamu direset. Pilih kelas lagi dengan /class.");
                break;
            case "setclass" when a.Parameters.Count >= 3 && Enum.TryParse<PlayerClass>(a.Parameters[2], true, out var c) && c != PlayerClass.None:
                d.Class = c.ToString();
                a.Player.SendSuccessMessage($"Kelas {target.Name} = {d.Class}");
                break;
            default:
                a.Player.SendErrorMessage("Argumen tidak valid.");
                return;
        }
        SaveData();
    }
}
