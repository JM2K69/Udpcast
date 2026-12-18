using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Udpcast.Core;

/// <summary>
/// Canal de contrôle entre le serveur et les clients, EN PLUS du protocole udpcast.
/// udpcast ne transmet que le contenu d'un fichier : il ne connaît ni son nom ni sa taille.
/// Le serveur annonce donc chaque fichier (nom, taille) en multicast, et chaque client
/// renvoie régulièrement son état au serveur (unicast), pour l'affichage.
/// Les messages sont de petits documents JSON dans des datagrammes UDP.
/// </summary>
public static class Constantes
{
    /// <summary>Groupe multicast des annonces du serveur (plage 239.255/16 = portée locale).</summary>
    public const string GroupeControle = "239.255.42.42";
    /// <summary>Port des annonces serveur → clients (multicast).</summary>
    public const int PortAnnonces = 9010;
    /// <summary>Port des états clients → serveur (unicast).</summary>
    public const int PortEtats = 9011;
    /// <summary>
    /// Adresse multicast de « rendez-vous » d'udpcast : les récepteurs y cherchent l'émetteur
    /// (au lieu du broadcast par défaut, souvent filtré sur les réseaux d'établissement).
    /// </summary>
    public const string GroupeRendezVous = "239.255.42.43";

    /// <summary>Port de base d'udpcast (udpcast utilise ce port et le suivant).</summary>
    public const int PortBaseDefaut = 9000;
}

/// <summary>États successifs d'un fichier, vus par le serveur et annoncés aux clients.</summary>
public static class EtatsAnnonce
{
    /// <summary>Serveur ouvert mais aucune diffusion en cours.</summary>
    public const string Inactif = "inactif";
    /// <summary>Le fichier va partir : les clients lancent leur récepteur maintenant.</summary>
    public const string Attente = "attente";
    /// <summary>Le transfert a commencé : trop tard pour s'y joindre.</summary>
    public const string Transfert = "transfert";
    /// <summary>Mode pools : le serveur attend que X postes soient prêts pour lancer la session suivante.</summary>
    public const string SalleAttente = "salle d'attente";
}

/// <summary>États d'un client, renvoyés au serveur.</summary>
public static class EtatsClient
{
    public const string Pret = "prêt";
    public const string Desactive = "en pause";
    public const string Connexion = "connexion";
    public const string Reception = "réception";
    public const string Verification = "vérification";
    public const string Termine = "terminé";
    public const string Erreur = "erreur";
}

/// <summary>Message envoyé par le serveur (multicast) environ une fois par seconde.</summary>
public sealed record Annonce(
    string Session,      // identifiant de la diffusion en cours (change à chaque clic sur « Diffuser »)
    int Index,           // numéro du fichier dans la diffusion (0, 1, 2...)
    int Nombre,          // nombre total de fichiers
    string Nom,          // nom du fichier (sans chemin)
    long Taille,         // taille en octets
    int PortBase,        // port udpcast à utiliser
    string Etat,         // voir EtatsAnnonce
    string NomServeur,   // nom du poste serveur, pour l'affichage
    string[]? Postes = null,  // mode pools : seuls ces postes reçoivent (null = tous les postes)
    int Pool = 0,             // mode pools : numéro du pool (0 = pas de pool)
    string? Message = null,   // texte informatif affiché par les clients en attente
    string[]? Exclus = null,  // mode pools : postes déjà servis dans cette diffusion
    string? Compression = null,        // "gzip" si les données sont compressées pendant l'envoi
    bool Verification = false,         // le serveur fournira l'empreinte SHA-256 du fichier
    string? SessionEmpreintes = null,  // session à laquelle se rapportent les empreintes ci-dessous
    Dictionary<int, string>? Empreintes = null, // index du fichier -> SHA-256 (hexadécimal), fichier annoncé et précédents seulement
    string[]? Vus = null,               // postes dont le serveur reçoit les états : un client absent de la liste n'est pas entendu
    string? RendezVous = null,          // adresse multicast de rendez-vous d'udpcast (null = broadcast)
    string? IdServeur = null,          // identifiant de l'instance du serveur (un serveur émet sur plusieurs cartes, donc plusieurs IP)
    bool ForcerEnvoi = false,          // « Ne pas renvoyer les fichiers déjà présents » décoché : le poste reçoit même s'il a le fichier
    long Sequence = 0);                // numéro croissant (millisecondes du serveur) : annonce rejouée ou arrivée en retard écartée (0 = ancien serveur)

/// <summary>Message envoyé par un client (unicast vers le serveur) environ une fois par seconde.</summary>
public sealed record EtatClient(
    string Poste,
    string Etat,         // voir EtatsClient
    string? Fichier,
    long Octets,
    long Taille,
    string? Message,
    string? Session = null,   // dernière session à laquelle le client a participé
    int Reussis = 0,          // nombre de fichiers reçus avec succès dans cette session
    int[]? Presents = null);  // index des fichiers de cette session déjà présents (même SHA-256) sur le poste

/// <summary>Résultat du décodage d'un datagramme du canal de contrôle.</summary>
public enum Decodage
{
    /// <summary>Message valide, signé avec notre code de salle.</summary>
    Valide,
    /// <summary>Pas un message de cette application (ou type différent) : à ignorer.</summary>
    Etranger,
    /// <summary>Message de l'application mais signé avec un autre code de salle.</summary>
    MauvaisCode,
}

/// <summary>
/// Encodage des messages : signature "UGUI2", type (1 octet), HMAC-SHA256 (32 octets), JSON.
/// Le HMAC est calculé avec une clé dérivée du « code de salle » : un serveur ou un client
/// qui n'a pas le même code est ignoré. Sans code, la clé est fixe (aucune protection).
/// </summary>
public static class Json
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly byte[] Signature = "UGUI2"u8.ToArray();
    private const int TailleHmac = 32;

    /// <summary>Clé HMAC dérivée du code de salle (vide = pas de protection).</summary>
    public static byte[] DeriverCle(string? code) =>
        System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("UdpcastGui|code de salle|" + (code ?? "").Trim()));

    internal static byte[] Encoder<T>(char type, T message, byte[] cle)
    {
        var corps = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        int entete = Signature.Length + 1;
        var paquet = new byte[entete + TailleHmac + corps.Length];
        Signature.CopyTo(paquet, 0);
        paquet[Signature.Length] = (byte)type;
        corps.CopyTo(paquet, entete + TailleHmac);
        Hmac(cle, type, corps).CopyTo(paquet, entete);
        return paquet;
    }

    private static byte[] Hmac(byte[] cle, char type, ReadOnlySpan<byte> corps)
    {
        Span<byte> donnees = new byte[1 + corps.Length];
        donnees[0] = (byte)type;
        corps.CopyTo(donnees[1..]);
        return System.Security.Cryptography.HMACSHA256.HashData(cle, donnees);
    }

    internal static Decodage Decoder<T>(byte[] paquet, char type, byte[] cle, out T? message) where T : class
    {
        message = null;
        int entete = Signature.Length + 1;
        if (paquet.Length <= entete + TailleHmac || !paquet.AsSpan(0, Signature.Length).SequenceEqual(Signature)
            || paquet[Signature.Length] != (byte)type)
            return Decodage.Etranger;
        var corps = paquet.AsSpan(entete + TailleHmac);
        var attendu = Hmac(cle, type, corps);
        if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(attendu, paquet.AsSpan(entete, TailleHmac)))
            return Decodage.MauvaisCode;
        try
        {
            message = JsonSerializer.Deserialize<T>(corps, Options);
            return message != null ? Decodage.Valide : Decodage.Etranger;
        }
        catch (JsonException)
        {
            return Decodage.Etranger;
        }
    }
}
