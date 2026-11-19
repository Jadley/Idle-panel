using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;

namespace PainelPokeIdle;

internal sealed class ExtensionCatalog
{
    public const string HuntFile = "Hunt-for-PokeIdle-1.0.20.zip";
    private const string HuntDigest = "8425c5d25d0f2a31acb958be1719b8db53514fc9c69fb2a5ec81bd9a3ccf2150";
    private readonly LocalStore store;
    private readonly SemaphoreSlim sync = new SemaphoreSlim(1, 1);
    public ExtensionCatalog(LocalStore store) { this.store = store; }

    private string Folder(Guid key) => Path.Combine(store.Root, "Extensoes", key.ToString("N"));

    public void InstallBundled()
    {
        var source = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Extensoes", HuntFile);
        if (!store.Data.HuntImported && File.Exists(source))
            Import(source, _ => true, true);
    }

    public void ImportSelection(string path, Func<string, bool> approve)
    {
        if (!Path.GetFileName(path).Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
        { Import(path, approve); return; }

        string folder = Path.GetDirectoryName(Path.GetFullPath(path));
        string temp = Path.GetTempFileName();
        try
        {
            using (var output = new FileStream(temp, FileMode.Truncate, FileAccess.Write))
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
            {
                var pending = new Stack<string>();
                pending.Push(folder);
                long bytes = 0;
                int files = 0;
                while (pending.Count != 0)
                    foreach (string file in Directory.EnumerateFileSystemEntries(pending.Pop()))
                    {
                        if (file.Equals(temp, StringComparison.OrdinalIgnoreCase)) continue;
                        var flags = File.GetAttributes(file);
                        if ((flags & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidDataException("A pasta contém um link. Importe o ZIP original.");
                        if ((flags & FileAttributes.Directory) != 0) { pending.Push(file); continue; }
                        bytes += new FileInfo(file).Length;
                        if (++files > 20000 || bytes > 256L * 1024 * 1024)
                            throw new InvalidDataException("A pasta excede o tamanho de uma extensão.");
                        zip.CreateEntryFromFile(file, file.Substring(folder.Length).TrimStart(Path.DirectorySeparatorChar).Replace('\\', '/'));
                    }
            }
            Import(temp, approve);
        }
        finally { File.Delete(temp); }
    }

    private static IEnumerable<string> Strings(Dictionary<string, object> data, string key)
    {
        if (data.TryGetValue(key, out var value) && value is IEnumerable list && !(value is string))
            return list.OfType<string>();
        return Enumerable.Empty<string>();
    }

    public void Import(string zipPath, Func<string, bool> approve, bool bundled = false)
    {
        using var stream = File.OpenRead(zipPath);
        using var sha = SHA256.Create();
        string digest = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        if (bundled && digest != HuntDigest) throw new InvalidDataException("O ZIP da /hunt difere do pacote verificado.");
        if (store.Data.Addons.Any(a => a.Digest == digest))
        {
            if (bundled) { store.Data.HuntImported = true; store.Save(); return; }
            throw new InvalidDataException("Este pacote já está no catálogo.");
        }
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var manifest = archive.GetEntry("manifest.json") ?? throw new InvalidDataException("O ZIP precisa ter manifest.json na raiz.");
        if (manifest.Length > 1024 * 1024) throw new InvalidDataException("Manifesto muito grande.");
        using var reader = new StreamReader(manifest.Open());
        var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
        if (data == null || !data.TryGetValue("name", out var value) || !(value is string name) || string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("A extensão não tem um nome no manifesto.");
        var access = Strings(data, "permissions").Concat(Strings(data, "host_permissions"));
        if (data.TryGetValue("content_scripts", out var scripts) && scripts is IEnumerable entries)
            access = access.Concat(entries.OfType<Dictionary<string, object>>().SelectMany(script => Strings(script, "matches")));
        string permissions = string.Join(", ", access.Distinct());
        if (!approve(name + (permissions.Length == 0 ? "" : "\n\nAcessos declarados: " + permissions))) return;
        var addon = new Addon { Key = Guid.NewGuid(), Name = name, Digest = digest };
        string folder = Folder(addon.Key);
        Directory.CreateDirectory(folder);
        try
        {
            // Files starting with an underscore are reserved by WebView2. _metadata is Chrome's store receipt.
            long bytes = 0;
            if (archive.Entries.Count > 20000) throw new InvalidDataException("ZIP com entradas demais.");
            foreach (var entry in archive.Entries)
            {
                string path = entry.FullName.Replace('\\', '/');
                if (path.StartsWith("_metadata/", StringComparison.Ordinal)) continue;
                string[] parts = path.TrimEnd('/').Split('/');
                if (parts.Any(p => p.Length == 0 || p.EndsWith(".") || p.EndsWith(" ") ||
                                    p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || IsDevice(p)))
                    throw new InvalidDataException("Nome de arquivo inválido no ZIP.");
                string target = Path.GetFullPath(Path.Combine(folder, path));
                if (!target.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Caminho inválido no ZIP.");
                if (path.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                bytes = checked(bytes + entry.Length);
                if (bytes > 256L * 1024 * 1024) throw new InvalidDataException("A extensão excede 256 MB.");
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                entry.ExtractToFile(target);
            }
            var previousHunt = store.Data.HuntImported;
            store.Data.Addons.Add(addon);
            if (bundled) store.Data.HuntImported = true;
            try { store.Save(); }
            catch { store.Data.Addons.Remove(addon); store.Data.HuntImported = previousHunt; throw; }
        }
        catch { Directory.Delete(folder, true); throw; }
    }

    private static bool IsDevice(string part)
    {
        string stem = part.Split('.')[0].ToUpperInvariant();
        return stem == "CON" || stem == "NUL" || stem == "PRN" || stem == "AUX" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]));
    }

    public async Task<string> SyncAsync(int index, CoreWebView2Profile profile)
    {
        await sync.WaitAsync();
        try
        {
            var errors = new List<string>();
            if (store.Data.Addons.Count == 0) return "";
            var installed = await profile.GetBrowserExtensionsAsync();
            foreach (var item in store.Data.Addons.ToArray())
            {
                try
                {
                    string id = item.ProfileIds[index];
                    var extension = installed.FirstOrDefault(e => e.Id == id);
                    if (!item.Removing)
                    {
                        if (extension == null && item.Enabled)
                        {
                            extension = await profile.AddBrowserExtensionAsync(Folder(item.Key));
                            item.ProfileIds[index] = extension.Id;
                            store.Save();
                        }
                        if (extension != null && extension.IsEnabled != item.Enabled)
                            await extension.EnableAsync(item.Enabled);
                        continue;
                    }
                    if (extension != null) await extension.RemoveAsync();
                    item.RemovedFrom[index] = true;
                    if (Enumerable.Range(0, store.Data.Accounts.Length).All(i => item.RemovedFrom[i] || string.IsNullOrEmpty(item.ProfileIds[i])))
                    {
                        if (Directory.Exists(Folder(item.Key))) Directory.Delete(Folder(item.Key), true);
                        store.Data.Addons.Remove(item);
                    }
                    store.Save();
                }
                catch (Exception e) { errors.Add(item.Name + ": " + e.Message); }
            }
            return string.Join(Environment.NewLine, errors);
        }
        finally { sync.Release(); }
    }
}
