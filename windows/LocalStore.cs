using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace PainelPokeIdle;

public sealed class SessionOptions
{
    public string Name { get; set; }
    public bool Alerts { get; set; } = true;
    public bool AutoReload { get; set; } = true;
    public bool AutoBuyBalls { get; set; }
    public int BallId { get; set; } = 3; // 1=Poké, 2=Great, 3=Ultra, 4=Premier/Master conforme catálogo
    public int MinBalls { get; set; } = 100;
    public int BuyBallsQty { get; set; } = 200;
    public bool AutoBuyPotions { get; set; }
    public int PotionId { get; set; } = 202; // 200..204 (Small..Ultimate Potion)
    public int MinPotions { get; set; } = 50;
    public int BuyPotionsQty { get; set; } = 100;
    public bool AutoBuyRevives { get; set; }
    public int ReviveId { get; set; } = 205; // 205=Revive, 206=Max Revive
    public int MinRevives { get; set; } = 20;
    public int BuyRevivesQty { get; set; } = 50;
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
}

public sealed class Preferences
{
    public const int MaxAccounts = 4;
    public SessionOptions[] Accounts { get; set; } = {
        new SessionOptions { Name = "Conta 1" }, new SessionOptions { Name = "Conta 2" },
        new SessionOptions { Name = "Conta 3" }, new SessionOptions { Name = "Conta 4" }
    };
    public int ScreenCount { get; set; } = 2;
    public string LayoutMode { get; set; } = "grid";
    public List<Addon> Addons { get; set; } = new List<Addon>();
    public string Theme { get; set; } = "system";
    public bool Sidebar { get; set; } = true;
    public bool HuntImported { get; set; }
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
                expanded[i] = i < Data.Accounts.Length ? Data.Accounts[i] : new SessionOptions { Name = "Conta " + (i + 1) };
            Data.Accounts = expanded;
        }
        if (Data.ScreenCount < 1 || Data.ScreenCount > Preferences.MaxAccounts) Data.ScreenCount = 2;
        if (Data.LayoutMode != "cols" && Data.LayoutMode != "grid") Data.LayoutMode = "grid";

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
