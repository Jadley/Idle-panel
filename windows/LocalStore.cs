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
}

public sealed class Addon
{
    public Guid Key { get; set; }
    public string Name { get; set; }
    public string Digest { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Removing { get; set; }
    public string[] ProfileIds { get; set; } = new string[2];
    public bool[] RemovedFrom { get; set; } = new bool[2];
}

public sealed class Preferences
{
    public SessionOptions[] Accounts { get; set; } = {
        new SessionOptions { Name = "Conta 1" }, new SessionOptions { Name = "Conta 2" }
    };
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
        if (Data?.Accounts?.Length != 2 || Data.Accounts.Any(a => a == null) || Data.Addons == null ||
            Data.Addons.Any(a => a == null || a.Key == Guid.Empty || a.ProfileIds?.Length != 2 || a.RemovedFrom?.Length != 2))
            throw new InvalidDataException("Configuração inválida em " + file);
    }

    public void Save()
    {
        string temp = file + ".tmp";
        File.WriteAllText(temp, json.Serialize(Data), Encoding.UTF8);
        if (File.Exists(file)) File.Replace(temp, file, null);
        else File.Move(temp, file);
    }
}
