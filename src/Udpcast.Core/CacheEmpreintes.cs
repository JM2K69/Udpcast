using System.Security.Cryptography;
using System.Text.Json;

namespace Udpcast.Core;

/// <summary>
/// Mémorise l'empreinte SHA-256 des fichiers (chemin + taille + date de modification),
/// pour ne pas relire 15 Go à chaque fois. Enregistré dans %APPDATA%\UdpcastGui\nom.json.
/// Une seule instance par fichier de cache dans le processus (partagée, protégée par un verrou).
/// </summary>
public sealed class CacheEmpreintes
{
    private static readonly Dictionary<string, CacheEmpreintes> Instances = new();
    private readonly string _fichier;
    private readonly object _verrou = new();
    private Dictionary<string, string> _empreintes;

    public static CacheEmpreintes Ouvrir(string nom)
    {
        lock (Instances)
        {
            if (!Instances.TryGetValue(nom, out var c))
                Instances[nom] = c = new CacheEmpreintes(nom);
            return c;
        }
    }

    private CacheEmpreintes(string nom)
    {
        _fichier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UdpcastGui", nom + ".json");
        try
        {
            _empreintes = File.Exists(_fichier)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_fichier)) ?? new()
                : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            _empreintes = new();
        }
    }

    private static string? Cle(string chemin)
    {
        try
        {
            var fi = new FileInfo(chemin);
            return fi.Exists ? $"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}" : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Empreinte connue du fichier dans son état actuel, ou null.</summary>
    public string? Lire(string chemin)
    {
        var cle = Cle(chemin);
        if (cle == null) return null;
        lock (_verrou) return _empreintes.GetValueOrDefault(cle);
    }

    /// <summary>Mémorise l'empreinte du fichier dans son état actuel (à appeler après l'avoir fermé).</summary>
    public void Ecrire(string chemin, string empreinte)
    {
        var cle = Cle(chemin);
        if (cle == null) return;
        lock (_verrou)
        {
            // On retire les anciennes entrées du même fichier (autre taille ou autre date)
            string prefixe = cle[..(cle.IndexOf('|') + 1)];
            foreach (var k in _empreintes.Keys.Where(k => k.StartsWith(prefixe, StringComparison.OrdinalIgnoreCase)).ToList())
                _empreintes.Remove(k);
            _empreintes[cle] = empreinte.ToUpperInvariant();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_fichier)!);
                // Écrit à côté puis remplace : une coupure pendant l'écriture ne perd plus tout le cache
                string temporaire = _fichier + ".tmp";
                File.WriteAllText(temporaire, JsonSerializer.Serialize(_empreintes));
                File.Move(temporaire, _fichier, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Calcule (ou relit dans le cache) l'empreinte d'un fichier, avec progression (0 à 1).</summary>
    public async Task<string?> Calculer(string chemin, Action<double>? progression, CancellationToken jeton)
    {
        if (Lire(chemin) is string connue) return connue;
        try
        {
            await using var f = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                                               1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
            long total = f.Length, lus = 0;
            var avant = File.GetLastWriteTimeUtc(chemin);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var tampon = new byte[1 << 20];
            int n;
            while ((n = await f.ReadAsync(tampon, jeton)) > 0)
            {
                sha.AppendData(tampon, 0, n);
                lus += n;
                progression?.Invoke(total > 0 ? (double)lus / total : 1);
            }
            string e = Convert.ToHexString(sha.GetHashAndReset());
            // Fichier modifié pendant la lecture : l'empreinte ne vaut rien
            if (File.GetLastWriteTimeUtc(chemin) != avant) return null;
            Ecrire(chemin, e);
            return e;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
