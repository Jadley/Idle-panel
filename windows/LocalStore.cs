using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace PainelPokeIdle;

public sealed class SessionOptions
{
    public int ProfileSlot { get; set; }
    public string Name { get; set; }
    public bool Off { get; set; }
    public bool Muted { get; set; }
    public bool Alerts { get; set; } = true;
    public bool AutoReload { get; set; } = true;

    // Recompra Inteligente (Restock)
    public bool AutoBuyBalls { get; set; }
    public int BallId { get; set; } = 3; // 1=Poké, 2=Great, 3=Ultra, 4=Premier/Master conforme catálogo
    public int MinBalls { get; set; } = 1000;
    public int KeepBalls { get; set; } = 5000;
    public int BuyBallsQty { get; set; } = 200;

    public bool AutoBuyPotions { get; set; }
    public int PotionId { get; set; } = 0; // 0 = Melhor Custo-Benefício Automático, 200..204 = Small..Ultimate, 70070 = Golden Potion
    public int MinPotions { get; set; } = 500;
    public int KeepPotions { get; set; } = 2000;
    public int BuyPotionsQty { get; set; } = 100;
    public bool PotionFirst { get; set; } = true; // Pôr poção escolhida em 1º na fila "Usar Poções"

    public bool AutoBuyRevives { get; set; }
    public int ReviveId { get; set; } = 205; // 205=Revive, 206=Max Revive
    public int MinRevives { get; set; } = 100;
    public int KeepRevives { get; set; } = 500;
    public int BuyRevivesQty { get; set; } = 50;

    public long GoldFloor { get; set; } = 100000; // Nunca comprar abaixo deste piso de ouro

    // Lives Twitch & Kick por conta
    public bool LivesEnabled { get; set; }
    public string[] TwitchSlotChoices { get; set; } = { "auto", "auto" };
    public string[] KickSlotChoices { get; set; } = { "auto", "auto" };
    public LiveViewerSelection LiveView { get; set; } = new LiveViewerSelection();
    public string AutoRedeemTwitch { get; set; } = ""; // "", "xp", "capture", "lure"
    public string AutoRedeemKick { get; set; } = "";   // "", "xp", "capture", "lure"
}

public sealed class Addon
{
    public Guid Key { get; set; }
    public string Name { get; set; }
    public string Digest { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Removing { get; set; }
    public string[] ProfileIds { get; set; } = new string[4];
    public bool[] RemovedFrom { get; set; } = new bool[4];
    public int AutoHuntPatchedProfiles { get; set; }
}

public sealed class Preferences
{
    public const int MaxAccounts = 4;
    public static readonly double[] ZoomLevels = { 0.5, 0.67, 0.75, 0.8, 0.9, 1.0, 1.1, 1.25, 1.5 };

    public SessionOptions[] Accounts { get; set; } = {
        new SessionOptions { ProfileSlot = 1, Name = "Conta 1" },
        new SessionOptions { ProfileSlot = 2, Name = "Conta 2" },
        new SessionOptions { ProfileSlot = 3, Name = "Conta 3" },
        new SessionOptions { ProfileSlot = 4, Name = "Conta 4" }
    };
    public int ScreenCount { get; set; } = 2;
    public int[] SingleViewProfiles { get; set; } = Array.Empty<int>();
    public int[] DualViewProfiles { get; set; } = Array.Empty<int>();
    public string LayoutMode { get; set; } = "grid"; // "grid", "cols", "focus"
    public string LayoutBeforeFocus { get; set; } = "grid";
    public int FocusedIndex { get; set; } = -1;
    public bool StackedTwo { get; set; }
    public double Zoom { get; set; } = 1.0;
    public double ZoomOutsideFocus { get; set; } = 1.0;
    public bool Ultra { get; set; }
    public bool ReduceMotion { get; set; } = true;

    // Configuração global de Lives
    public bool ClaimTwitchChest { get; set; } = true;
    public int TwitchSlotCount { get; set; } = 2;
    public int KickSlotCount { get; set; } = 2;
    public string[] TwitchChannels { get; set; } = {
        "tftoddy", "clovaobengala", "axtlol", "patopapao", "matta", "guaxilol1",
        "rodil", "cogu", "luccatv", "faasii", "biscoitao", "techzz", "dersin2k", "denissnidertv"
    };
    public string[] KickChannels { get; set; } = { "biscoitao", "yetz", "surskity" };

    public List<Addon> Addons { get; set; } = new List<Addon>();
    public string Theme { get; set; } = "system";
    public bool Sidebar { get; set; } = true;
    public bool HuntImported { get; set; }
    public bool AutoHuntImported { get; set; }

    internal int[] ActiveAccountIndices()
    {
        var preferred = ScreenCount switch
        {
            1 => SingleViewProfiles,
            2 => DualViewProfiles,
            _ => null
        };
        return (preferred ?? Array.Empty<int>()).Take(ScreenCount)
            .Select(profile => Array.FindIndex(Accounts, account => account.ProfileSlot == profile))
            .Where(index => index >= 0)
            .Concat(Enumerable.Range(0, Accounts.Length))
            .Distinct().Take(ScreenCount).ToArray();
    }

    internal bool SetVisibleAccount(int screen, int profile)
    {
        var selected = ActiveAccountIndices();
        int index = Array.FindIndex(Accounts, account => account.ProfileSlot == profile);
        if (ScreenCount > 2 || screen < 0 || screen >= selected.Length || index < 0 || selected[screen] == index)
            return false;
        int previous = selected[screen];
        int other = Array.IndexOf(selected, index);
        selected[screen] = index;
        if (other >= 0) selected[other] = previous;

        var profiles = selected.Select(i => Accounts[i].ProfileSlot).ToArray();
        if (ScreenCount == 1) SingleViewProfiles = profiles;
        else DualViewProfiles = profiles;
        if (FocusedIndex == previous && other < 0) FocusedIndex = index;
        return true;
    }

    public static double ClosestZoom(double z)
    {
        if (z <= 0) return 1.0;
        return ZoomLevels.OrderBy(level => Math.Abs(level - z)).First();
    }
}

internal sealed class LocalStore
{
    public string Root { get; }
    public Preferences Data { get; }
    private readonly string file;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();

    public LocalStore(string root)
    {
        Root = Directory.CreateDirectory(root).FullName;
        file = Path.Combine(Root, "painel.json");
        Data = File.Exists(file) ? json.Deserialize<Preferences>(File.ReadAllText(file)) : new Preferences();
        if (Data == null || Data.Accounts == null || Data.Accounts.Length < 1 || Data.Accounts.Length > Preferences.MaxAccounts ||
            Data.Accounts.Any(a => a == null) || Data.Addons == null)
            throw new InvalidDataException("Configuração inválida em " + file);

        if (Data.Accounts.Length < Preferences.MaxAccounts)
        {
            var expanded = new SessionOptions[Preferences.MaxAccounts];
            for (int i = 0; i < Preferences.MaxAccounts; i++)
                expanded[i] = i < Data.Accounts.Length ? Data.Accounts[i] : new SessionOptions { ProfileSlot = i + 1, Name = "Conta " + (i + 1) };
            Data.Accounts = expanded;
        }

        var usedSlots = new HashSet<int>();
        for (int i = 0; i < Preferences.MaxAccounts; i++)
        {
            var acc = Data.Accounts[i];
            if (acc.ProfileSlot < 1 || acc.ProfileSlot > Preferences.MaxAccounts || !usedSlots.Add(acc.ProfileSlot))
            {
                int free = Enumerable.Range(1, Preferences.MaxAccounts).First(s => !usedSlots.Contains(s));
                acc.ProfileSlot = free;
                usedSlots.Add(free);
            }
            if (acc.KeepBalls < acc.MinBalls) acc.KeepBalls = acc.MinBalls + Math.Max(100, acc.BuyBallsQty);
            if (acc.KeepPotions < acc.MinPotions) acc.KeepPotions = acc.MinPotions + Math.Max(50, acc.BuyPotionsQty);
            if (acc.KeepRevives < acc.MinRevives) acc.KeepRevives = acc.MinRevives + Math.Max(20, acc.BuyRevivesQty);
            if (acc.GoldFloor < 0) acc.GoldFloor = 0;
            if (acc.TwitchSlotChoices == null || acc.TwitchSlotChoices.Length == 0) acc.TwitchSlotChoices = new[] { "auto", "auto" };
            if (acc.KickSlotChoices == null || acc.KickSlotChoices.Length == 0) acc.KickSlotChoices = new[] { "auto", "auto" };
            acc.LiveView ??= new LiveViewerSelection();
            acc.AutoRedeemTwitch ??= "";
            acc.AutoRedeemKick ??= "";
        }

        if (Data.ScreenCount < 1 || Data.ScreenCount > Preferences.MaxAccounts) Data.ScreenCount = 2;
        if (Data.LayoutMode != "cols" && Data.LayoutMode != "grid" && Data.LayoutMode != "focus") Data.LayoutMode = "grid";
        if (Data.LayoutBeforeFocus != "cols" && Data.LayoutBeforeFocus != "grid") Data.LayoutBeforeFocus = "grid";
        if (Data.LayoutMode == "focus" && !Data.ActiveAccountIndices().Contains(Data.FocusedIndex))
        {
            Data.LayoutMode = Data.LayoutBeforeFocus;
            Data.FocusedIndex = -1;
        }
        Data.Zoom = Preferences.ClosestZoom(Data.Zoom);
        Data.ZoomOutsideFocus = Preferences.ClosestZoom(Data.ZoomOutsideFocus);
        Data.TwitchSlotCount = Math.Max(1, Math.Min(4, Data.TwitchSlotCount <= 0 ? 2 : Data.TwitchSlotCount));
        Data.KickSlotCount = Math.Max(1, Math.Min(4, Data.KickSlotCount <= 0 ? 2 : Data.KickSlotCount));
        if (Data.TwitchChannels == null || Data.TwitchChannels.Length == 0)
            Data.TwitchChannels = new Preferences().TwitchChannels;
        if (Data.KickChannels == null || Data.KickChannels.Length == 0)
            Data.KickChannels = new Preferences().KickChannels;

        foreach (var addon in Data.Addons)
        {
            if (addon == null || addon.Key == Guid.Empty || addon.ProfileIds == null || addon.RemovedFrom == null ||
                addon.ProfileIds.Length < 2 || addon.RemovedFrom.Length < 2 ||
                addon.ProfileIds.Length > Preferences.MaxAccounts || addon.RemovedFrom.Length > Preferences.MaxAccounts)
                throw new InvalidDataException("Configuração inválida em " + file);
            if (addon.ProfileIds.Length < Preferences.MaxAccounts)
            {
                var pids = new string[Preferences.MaxAccounts];
                Array.Copy(addon.ProfileIds, pids, addon.ProfileIds.Length);
                addon.ProfileIds = pids;
            }
            if (addon.RemovedFrom.Length < Preferences.MaxAccounts)
            {
                var rem = new bool[Preferences.MaxAccounts];
                Array.Copy(addon.RemovedFrom, rem, addon.RemovedFrom.Length);
                for (int i = addon.RemovedFrom.Length; i < Preferences.MaxAccounts; i++) rem[i] = true;
                addon.RemovedFrom = rem;
            }
        }
    }

    public void Save()
    {
        string temp = file + ".tmp";
        File.WriteAllText(temp, json.Serialize(Data), Encoding.UTF8);
        if (File.Exists(file)) File.Replace(temp, file, null);
        else File.Move(temp, file);
    }
}
