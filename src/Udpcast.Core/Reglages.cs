using System.Text.Json;

namespace Udpcast.Core;

/// <summary>Réglages du serveur, enregistrés entre deux lancements.</summary>
public sealed class ReglagesServeur
{
    public string Langue { get; set; } = "fr";
    public string? InterfaceIp { get; set; }
    public int PortBase { get; set; } = Constantes.PortBaseDefaut;
    public int DebitMbits { get; set; } = 500;
    public bool AttendreTousLesClients { get; set; } = true;
    public int MinRecepteurs { get; set; } = 1;
    public int AttenteMax { get; set; } = 60;
    public bool FullDuplex { get; set; } = true;
    public bool ModePools { get; set; }
    public int TaillePool { get; set; } = 10;
    public int AttentePool { get; set; }
    public bool Compression { get; set; }   // ancien réglage (≤ 1.2) : converti en profil Rapide
    public ProfilCompression? Profil { get; set; }
    public int Coeurs { get; set; }
    public bool ModeDirect { get; set; }
    public string CodeSalle { get; set; } = "";
    public bool IgnorerPresents { get; set; } = true;
    public bool RendezVousMulticast { get; set; } = true;
    public DateTime? Programmation { get; set; }
    public List<string> Fichiers { get; set; } = new();   // ancien format (≤ 1.4.1) : chemins seuls
    /// <summary>Liste à diffuser : chemin sur le disque + chemin relatif transmis aux clients.</summary>
    public List<ElementEnregistre>? Elements { get; set; }
}

public sealed class ElementEnregistre
{
    public string Chemin { get; set; } = "";
    public string? Relatif { get; set; }
}

/// <summary>Réglages du client.</summary>
public sealed class ReglagesClient
{
    public string Langue { get; set; } = "fr";
    public string? InterfaceIp { get; set; }
    public string? Dossier { get; set; }
    public bool Actif { get; set; } = true;
    public string CodeSalle { get; set; } = "";
}

/// <summary>Lecture/écriture JSON dans %APPDATA%\UdpcastGui.</summary>
public static class Reglages
{
    private static string Fichier(string nom) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UdpcastGui", nom + ".json");

    public static T Charger<T>(string nom) where T : new()
    {
        try
        {
            var f = Fichier(nom);
            if (File.Exists(f)) return JsonSerializer.Deserialize<T>(File.ReadAllText(f)) ?? new T();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new T();
    }

    public static void Sauver<T>(string nom, T valeur)
    {
        try
        {
            var f = Fichier(nom);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, JsonSerializer.Serialize(valeur, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Retrouve la carte réseau enregistrée (par son IP), sinon « Automatique ».</summary>
    public static InterfaceReseau Retrouver(IEnumerable<InterfaceReseau> liste, string? ip) =>
        liste.FirstOrDefault(i => !i.EstAuto && i.Ip.ToString() == ip) ?? liste.First();
}
