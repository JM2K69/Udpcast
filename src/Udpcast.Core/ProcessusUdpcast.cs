using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Udpcast.Core;

/// <summary>
/// Lance udp-sender ou udp-receiver en arrière-plan (sans fenêtre console)
/// et lit ce qu'il affiche pour en extraire la progression.
/// </summary>
public sealed class ProcessusUdpcast : IDisposable
{
    private Process? _p;
    private readonly TaskCompletionSource<int> _fin = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Chaque ligne affichée par udpcast (pour le journal).</summary>
    public event Action<string>? Ligne;
    /// <summary>Nombre d'octets transférés, mis à jour plusieurs fois par seconde.</summary>
    public event Action<long>? Progression;
    /// <summary>Pourcentage de paquets renvoyés par l'émetteur (pertes chez au moins un récepteur).</summary>
    public event Action<double>? Renvois;

    /// <summary>Se termine avec le code de sortie du programme (0 = succès).</summary>
    public Task<int> Fin => _fin.Task;

    public string LigneDeCommande { get; private set; } = "";

    /// <summary>Dernier message d'udpcast (hors progression) : explique souvent un arrêt anormal.</summary>
    public string? DerniereLigne { get; private set; }

    /// <summary>PID des processus udpcast lancés par cette application (pour ne pas les prendre pour des orphelins).</summary>
    private static readonly HashSet<int> NosProcessus = new();

    /// <summary>
    /// Arrête les udp-receiver/udp-sender restés ouverts (application fermée brutalement, plantage…) :
    /// ils gardent les ports 9000/9001 et empêchent le nouveau de démarrer.
    /// Seuls les exécutables au chemin indiqué sont concernés, jamais ceux en cours d'utilisation ici.
    /// </summary>
    public static int ArreterOrphelins(string exe)
    {
        int n = 0;
        foreach (var proc in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            try
            {
                lock (NosProcessus) if (NosProcessus.Contains(proc.Id)) continue;
                if (!string.Equals(proc.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) continue;
                proc.Kill();
                n++;
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            finally { proc.Dispose(); }
        }
        return n;
    }

    /// <summary>
    /// Si vrai, la sortie standard transporte les données reçues (udp-receiver sans --file) :
    /// elle n'est pas lue comme du texte mais exposée dans <see cref="SortieDonnees"/>.
    /// </summary>
    public bool SortieBinaire { get; init; }

    /// <summary>Flux des données écrites par udp-receiver sur sa sortie standard.</summary>
    public Stream SortieDonnees => _p?.StandardOutput.BaseStream ?? throw new InvalidOperationException("processus non démarré");

    public void Demarrer(string exe, IEnumerable<string> arguments)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,   // écrire une touche = « démarrer maintenant » (côté émetteur)
            RedirectStandardOutput = true,
            RedirectStandardError = true,   // udpcast affiche sa progression sur stderr
            StandardOutputEncoding = SortieBinaire ? null : Encoding.Latin1,
            StandardErrorEncoding = Encoding.Latin1,
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        LigneDeCommande = Path.GetFileName(exe) + " " + string.Join(" ", psi.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));

        _p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _p.Start();
        int pid = _p.Id;
        lock (NosProcessus) NosProcessus.Add(pid);

        var lectures = SortieBinaire ? new[] { Lire(_p.StandardError) } : new[] { Lire(_p.StandardError), Lire(_p.StandardOutput) };
        _ = Task.Run(async () =>
        {
            await _p.WaitForExitAsync();
            await Task.WhenAll(lectures);
            lock (NosProcessus) NosProcessus.Remove(pid);
            _fin.TrySetResult(_p.ExitCode);
        });
    }

    /// <summary>
    /// udp-sender attend d'avoir assez de récepteurs (ou une touche au clavier) avant d'envoyer.
    /// On simule l'appui sur une touche en écrivant dans son entrée standard.
    /// </summary>
    public void ForcerDepart()
    {
        try
        {
            _p?.StandardInput.Write('\n');
            _p?.StandardInput.Flush();
        }
        catch (IOException) { }
        catch (InvalidOperationException) { }
    }

    public void Arreter()
    {
        try
        {
            if (_p is { HasExited: false }) _p.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
    }

    /// <summary>
    /// Lit la sortie caractère par caractère : udpcast réécrit sa ligne de progression
    /// avec un retour chariot (\r) sans saut de ligne.
    /// </summary>
    private Task Lire(StreamReader flux) => Task.Run(async () =>
    {
        var ligne = new StringBuilder();
        var tampon = new char[4096];
        int n;
        while ((n = await flux.ReadAsync(tampon, 0, tampon.Length)) > 0)
        {
            for (int i = 0; i < n; i++)
            {
                char c = tampon[i];
                if (c == '\r' || c == '\n')
                {
                    if (ligne.Length > 0) Traiter(ligne.ToString());
                    ligne.Clear();
                }
                else ligne.Append(c);
            }
        }
        if (ligne.Length > 0) Traiter(ligne.ToString());
    });

    private void Traiter(string ligne)
    {
        if (LecteurProgression.Octets(ligne) is long octets)
        {
            Progression?.Invoke(octets);
            if (LecteurProgression.Renvois(ligne) is double r) Renvois?.Invoke(r);
        }
        else
        {
            DerniereLigne = ligne.Trim();
            Ligne?.Invoke(DerniereLigne);
        }
    }

    public void Dispose()
    {
        Arreter();
        _p?.Dispose();
    }
}

/// <summary>
/// Décode les lignes de progression d'udpcast :
///   émetteur : "bytes= 30 000 000  re-xmits=0000070 (  0.3%) slice=0091 -   0"
///   récepteur : "bytes= 12 345 678  ( 90.12 Mbps)"
/// Au-delà de 1 milliard d'octets, udpcast affiche des Kio (suffixe K), au-delà de 10^12 des Mio (M).
/// </summary>
public static class LecteurProgression
{
    /// <summary>« re-xmits=0000070 (  0.3%) » → 0.3</summary>
    public static double? Renvois(string ligne)
    {
        var m = System.Text.RegularExpressions.Regex.Match(ligne, @"re-xmits=\d+\s*\(\s*([\d.]+)%\)");
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static long? Octets(string ligne)
    {
        int debut = ligne.IndexOf("bytes=", StringComparison.Ordinal);
        if (debut < 0) return null;
        debut += 6;
        int fin = ligne.IndexOfAny(new[] { '(', 'r' }, debut);
        string nombre = (fin < 0 ? ligne[debut..] : ligne[debut..fin]).Trim();
        long multiplicateur = 1;
        if (nombre.EndsWith('K')) { multiplicateur = 1024; nombre = nombre[..^1]; }
        else if (nombre.EndsWith('M')) { multiplicateur = 1024 * 1024; nombre = nombre[..^1]; }
        nombre = nombre.Replace(" ", "");
        if (nombre.Length == 0) return 0;   // fichier vide : udpcast n'affiche aucun chiffre
        return long.TryParse(nombre, NumberStyles.None, CultureInfo.InvariantCulture, out long v) ? v * multiplicateur : null;
    }
}
