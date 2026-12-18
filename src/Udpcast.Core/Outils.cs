using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Udpcast.Core;

/// <summary>Base des objets affichés par l'interface (liaison de données WPF).</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Changer<T>(ref T champ, T valeur, [CallerMemberName] string? nom = null)
    {
        if (EqualityComparer<T>.Default.Equals(champ, valeur)) return false;
        champ = valeur;
        Notifier(nom);
        return true;
    }

    protected void Notifier(string? nom) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nom));

    /// <summary>
    /// Changement de langue : les textes calculés sont réaffichés. Appelé par le propriétaire de la liste (et non
    /// abonné à l'événement statique L.Changee, qui gardait en mémoire chaque fichier et chaque poste retirés).
    /// </summary>
    public void RafraichirTextes() => Notifier(null);
}

/// <summary>Une carte réseau et son adresse IPv4.</summary>
public sealed record InterfaceReseau(string Nom, string Description, IPAddress Ip)
{
    /// <summary>Choix « automatique » : on laisse le système décider.</summary>
    public static readonly InterfaceReseau Auto = new("auto", "Automatique", IPAddress.Any);

    public bool EstAuto => Ip.Equals(IPAddress.Any);

    /// <summary>Valeur de --interface pour udpcast : l'IP sous Windows, le nom de carte sous Linux.</summary>
    public string? ArgumentUdpcast => EstAuto ? null : OperatingSystem.IsWindows() ? Ip.ToString() : Nom;

    public string Libelle => EstAuto ? L.T("c.auto") : $"{Ip}  —  {Description}";

    public override string ToString() => Libelle;
}

public static class OutilsReseau
{
    /// <summary>
    /// Nom de ce poste tel que l'affichent le serveur et les postes : celui de Windows, ou la variable
    /// d'environnement UDPCAST_NOM_POSTE si elle est définie (démonstrations, captures, plusieurs postes sur un PC).
    /// </summary>
    public static string NomPoste =>
        Environment.GetEnvironmentVariable("UDPCAST_NOM_POSTE") is { Length: > 0 } nom ? nom.Trim() : Environment.MachineName;

    /// <summary>Dates et nombres toujours affichés à la française, quelle que soit la langue de Windows.</summary>
    public static readonly System.Globalization.CultureInfo Fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Liste les cartes réseau actives ayant une adresse IPv4 (VirtualBox, VPN... compris).</summary>
    public static List<InterfaceReseau> Interfaces(bool avecBoucleLocale = false)
    {
        var liste = new List<InterfaceReseau> { InterfaceReseau.Auto };
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (!avecBoucleLocale && ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var a in ni.GetIPProperties().UnicastAddresses)
                if (a.Address.AddressFamily == AddressFamily.InterNetwork)
                    liste.Add(new InterfaceReseau(ni.Name, ni.Description, a.Address));
        }
        return liste;
    }

    /// <summary>
    /// Adresses IPv4 des cartes actives qui acceptent le multicast (boucle locale exclue).
    /// En mode « Automatique », le canal de contrôle écoute et émet sur chacune d'elles : sinon Windows n'en
    /// utilise qu'une, celle de sa route par défaut, souvent une carte virtuelle (Hyper-V, VirtualBox, VPN).
    /// </summary>
    public static List<IPAddress> AdressesMulticast()
    {
        var liste = new List<IPAddress>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || !ni.SupportsMulticast
                    || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var a in ni.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && !liste.Contains(a.Address))
                        liste.Add(a.Address);
            }
        }
        catch (NetworkInformationException) { }
        return liste;
    }

    /// <summary>
    /// Abonne la socket au groupe multicast : sur la carte choisie, ou en « Automatique » sur toutes les cartes.
    /// Renvoie le nombre d'abonnements réussis.
    /// </summary>
    public static int RejoindreGroupe(UdpClient s, IPAddress groupe, InterfaceReseau itf)
    {
        if (!itf.EstAuto)
        {
            s.JoinMulticastGroup(groupe, itf.Ip);
            return 1;
        }
        int n = 0;
        foreach (var ip in AdressesMulticast())
        {
            // Une carte qui a plusieurs adresses n'accepte qu'un abonnement : les suivants échouent, sans conséquence
            try { s.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(groupe, ip)); n++; }
            catch (SocketException) { }
        }
        if (n == 0) { s.JoinMulticastGroup(groupe); n = 1; }   // aucune carte trouvée : choix de Windows
        return n;
    }

    /// <summary>
    /// Adresse IP locale que Windows utilise pour joindre <paramref name="distante"/> (carte « en face » du serveur).
    /// Aucun paquet n'est envoyé : connecter une socket UDP suffit à choisir la route.
    /// </summary>
    public static IPAddress? IpLocaleVers(IPAddress distante)
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Connect(distante, Constantes.PortEtats);
            return (s.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch (SocketException) { return null; }
    }

    public static string Taille(long octets) => octets switch
    {
        >= 1L << 30 => (octets / (double)(1L << 30)).ToString("0.00", L.Culture) + " " + L.T("u.go"),
        >= 1L << 20 => (octets / (double)(1L << 20)).ToString("0.0", L.Culture) + " " + L.T("u.mo"),
        >= 1L << 10 => (octets / 1024.0).ToString("0.0", L.Culture) + " " + L.T("u.ko"),
        _ => $"{octets} " + L.T("u.o"),
    };

    public static string Duree(TimeSpan d) =>
        d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes:00} min" :
        d.TotalMinutes >= 1 ? $"{d.Minutes} min {d.Seconds:00} s" : $"{d.Seconds} s";

    /// <summary>
    /// udpcast est un vieux programme C : il lit ses arguments dans la page de code ANSI de Windows.
    /// Un chemin avec des caractères hors de cette page (ex. « ő », « 文 ») serait illisible pour lui.
    /// On lui passe donc le nom court 8.3 (ex. C:\PROGRA~1\...), qui est toujours en ASCII.
    /// </summary>
    public static string CheminPourUdpcast(string chemin)
    {
        if (!OperatingSystem.IsWindows() || chemin.All(c => c < 128)) return chemin;
        var tampon = new StringBuilder(1024);
        uint n = GetShortPathNameW(chemin, tampon, (uint)tampon.Capacity);
        return n > 0 && n < tampon.Capacity ? tampon.ToString() : chemin;
    }

    /// <summary>
    /// Empêche la mise en veille automatique de Windows (à rappeler régulièrement :
    /// chaque appel remet à zéro le compteur d'inactivité). L'écran peut s'éteindre.
    /// </summary>
    public static void EmpecherVeille()
    {
        if (OperatingSystem.IsWindows()) SetThreadExecutionState(0x00000001 /* ES_SYSTEM_REQUIRED */);
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, uint bufferSize);

    /// <summary>
    /// Transforme un chemin relatif reçu du réseau (« MaVM/Virtual Hard Disks/disque.vhdx ») en chemin sûr
    /// sous <paramref name="dossier"/> : chaque morceau est nettoyé, « . » et « .. » sont refusés, un lecteur ou
    /// un chemin absolu ne peut pas être imposé. Renvoie null si le chemin est inutilisable.
    /// </summary>
    public static string? CheminRelatifSur(string dossier, string nom)
    {
        var morceaux = nom.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (morceaux.Length == 0 || morceaux.Length > 32) return null;
        var propres = new List<string>();
        foreach (var m in morceaux)
        {
            if (m.Trim() is "." or "..") return null;   // tentative de sortir du dossier de réception
            propres.Add(NomFichierSur(m));
        }
        string racine = Path.GetFullPath(dossier);
        string chemin = Path.GetFullPath(Path.Combine(racine, Path.Combine(propres.ToArray())));
        // Dernière vérification : le résultat doit rester DANS le dossier de réception
        string prefixe = racine.EndsWith(Path.DirectorySeparatorChar) ? racine : racine + Path.DirectorySeparatorChar;
        return chemin.StartsWith(prefixe, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            ? chemin : null;
    }

    /// <summary>Retire tout chemin et tout caractère interdit d'un nom de fichier reçu du réseau.</summary>
    public static string NomFichierSur(string nom)
    {
        nom = nom.Replace('\\', '/');
        nom = nom[(nom.LastIndexOf('/') + 1)..];
        var interdits = Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '|', '?', '*' }).ToHashSet();
        var propre = new string(nom.Select(c => interdits.Contains(c) || c < 32 ? '_' : c).ToArray()).Trim(' ', '.');
        return string.IsNullOrEmpty(propre) ? "fichier_recu" : propre;
    }

    /// <summary>
    /// Configure le pare-feu Windows (demande l'élévation administrateur, fenêtre UAC) :
    /// 1. supprime toutes les règles existantes de l'application et d'udpcast, y compris les règles de
    ///    BLOCAGE créées quand on ferme la fenêtre « Le pare-feu a bloqué certaines fonctionnalités »
    ///    (un blocage l'emporte toujours sur une autorisation) ;
    /// 2. autorise en entrée l'application, udp-sender et udp-receiver, sur tous les profils réseau ;
    /// 3. autorise les ports UDP utilisés.
    /// </summary>
    public static bool OuvrirPareFeu(int portBase)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var programmes = new List<string>();
        if (Environment.ProcessPath is string moi) programmes.Add(moi);
        foreach (var nom in new[] { "udp-sender", "udp-receiver" })
            try { programmes.Add(ExecutablesUdpcast.Chemin(nom)); } catch (IOException) { }

        string ports = $"{portBase}-{portBase + 1},{Constantes.PortAnnonces},{Constantes.PortEtats}";
        var cmd = new StringBuilder("netsh advfirewall firewall delete rule name=\"Udpcast GUI\" >nul");
        foreach (var p in programmes)
        {
            cmd.Append($" & netsh advfirewall firewall delete rule name=all program=\"{p}\" >nul");
            cmd.Append($" & netsh advfirewall firewall add rule name=\"Udpcast GUI\" dir=in action=allow program=\"{p}\" enable=yes profile=any >nul");
        }
        cmd.Append($" & netsh advfirewall firewall add rule name=\"Udpcast GUI\" dir=in action=allow protocol=UDP localport={ports} profile=any");
        try
        {
            var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + cmd)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            p?.WaitForExit(30000);
            return p?.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // l'utilisateur a refusé l'élévation
        }
    }
}

/// <summary>Trouve (ou extrait) udp-sender.exe et udp-receiver.exe.</summary>
public static class ExecutablesUdpcast
{
    /// <summary>
    /// Ordre de recherche :
    /// 1. variable d'environnement UDPCAST_BIN (dossier) — pratique pour les tests ;
    /// 2. le dossier de l'application (permet de remplacer par la version officielle) ;
    /// 3. sous Windows, la copie intégrée à l'application, extraite dans %LOCALAPPDATA%.
    /// </summary>
    public static string Chemin(string nomSansExtension)
    {
        string nomExe = OperatingSystem.IsWindows() ? nomSansExtension + ".exe" : nomSansExtension;

        var dossierEnv = Environment.GetEnvironmentVariable("UDPCAST_BIN");
        if (!string.IsNullOrEmpty(dossierEnv) && File.Exists(Path.Combine(dossierEnv, nomExe)))
            return Path.Combine(dossierEnv, nomExe);

        var aCote = Path.Combine(AppContext.BaseDirectory, nomExe);
        if (File.Exists(aCote)) return aCote;

        if (!OperatingSystem.IsWindows())
            throw new FileNotFoundException($"{nomExe} introuvable (définir UDPCAST_BIN)");

        // Copie intégrée, lue une fois par processus (quelques centaines de Ko)
        byte[] contenu;
        lock (Integres)
        {
            if (!Integres.TryGetValue(nomExe, out contenu!))
            {
                using var flux = Assembly.GetExecutingAssembly().GetManifestResourceStream(nomSansExtension + ".exe")
                                 ?? throw new FileNotFoundException($"{nomExe} absent de l'application");
                contenu = new byte[flux.Length];
                flux.ReadExactly(contenu);
                Integres[nomExe] = contenu;
            }
        }
        byte[] empreinte = System.Security.Cryptography.SHA256.HashData(contenu);
        string dossier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                      "UdpcastGui", "bin", Convert.ToHexString(empreinte)[..16]);
        Directory.CreateDirectory(dossier);
        string cible = Path.Combine(dossier, nomExe);
        // %LOCALAPPDATA% est modifiable par l'utilisateur (et par tout programme qu'il lance) : la copie
        // extraite est vérifiée par son SHA-256 à chaque lancement, et réécrite si elle a été modifiée.
        if (!CopieIntacte(cible, empreinte))
        {
            try { File.WriteAllBytes(cible, contenu); }
            catch (IOException) when (CopieIntacte(cible, empreinte)) { }   // une autre instance vient de l'écrire
        }
        return cible;
    }

    private static readonly Dictionary<string, byte[]> Integres = new();

    private static bool CopieIntacte(string chemin, byte[] empreinte)
    {
        try
        {
            using var f = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.Read);
            return System.Security.Cryptography.SHA256.HashData(f).AsSpan().SequenceEqual(empreinte);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
