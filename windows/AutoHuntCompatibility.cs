using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PainelPokeIdle;

internal static class AutoHuntCompatibility
{
    public const string Name = "Auto Hunt for PokeIdle";
    private const string OriginalHash = "da1c479ba95af110e7f8a192fe84403ffe32ccbe245773012b30875d742c02b6";
    private const string PatchedHash = "ccef36004dbe204b47ef53f8c24c1634b88b77591ee16ca518fb42ecd5d6edfd";

    // A assinatura do script distingue a versão conhecida, inclusive se o ZIP foi recriado a partir de uma pasta.
    public static bool Prepare(string folder)
    {
        var source = Path.Combine(folder, "src");
        var path = Path.Combine(source, "game.js");
        var script = new FileInfo(path);
        if (!script.Exists || (script.Length != 6921 && script.Length != 6828) ||
            IsLink(folder) || IsLink(source) || IsLink(path)) return false;

        var original = File.ReadAllBytes(path);
        var hash = Sha256(original);
        if (hash == PatchedHash) return true;
        if (hash != OriginalHash) return false;

        // O cliente atual do PokéIdle deixou de usar o módulo de Orre.
        var patched = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(original)
            .Replace("    golpesOrre: 'shared/herdar-golpes-orre.mjs',\n", "")
            .Replace("    mod.golpesOrre.herdarGolpesOrre(lista);\n", ""));
        if (Sha256(patched) != PatchedHash)
            throw new InvalidDataException("Não foi possível aplicar a compatibilidade do Auto Hunt.");

        var temp = Path.Combine(source, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, patched);
            File.Replace(temp, path, null);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return true;
    }

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static string Sha256(byte[] data)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
    }
}
