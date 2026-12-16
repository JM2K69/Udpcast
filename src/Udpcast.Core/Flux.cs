using System.Diagnostics;
using System.IO.Compression;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Threading.Channels;
using System.Runtime.InteropServices;

namespace Udpcast.Core;

/// <summary>
/// Flux d'écriture qui limite le débit (seau à jetons) et compte les octets écrits.
/// Placé juste avant udp-sender : c'est ce débit-là qui part sur le réseau (après compression).
/// </summary>
internal sealed class FluxLimite : Stream
{
    private readonly Stream _interne;
    private readonly double _octetsParSeconde;   // 0 = pas de limite
    private readonly Stopwatch _chrono = Stopwatch.StartNew();
    private double _credit;                        // octets que l'on peut écrire tout de suite
    private double _derniereMaj;

    public FluxLimite(Stream interne, double octetsParSeconde)
    {
        _interne = interne;
        _octetsParSeconde = octetsParSeconde;
    }

    public long Ecrits { get; private set; }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> tampon, CancellationToken jeton = default)
    {
        // Découpage en morceaux de 64 Ko pour une régulation fine
        while (tampon.Length > 0)
        {
            var morceau = tampon[..Math.Min(tampon.Length, 64 * 1024)];
            if (_octetsParSeconde > 0) await Attendre(morceau.Length, jeton);
            await _interne.WriteAsync(morceau, jeton);
            Ecrits += morceau.Length;
            tampon = tampon[morceau.Length..];
        }
    }

    private async Task Attendre(int n, CancellationToken jeton)
    {
        while (true)
        {
            double maintenant = _chrono.Elapsed.TotalSeconds;
            // Le crédit ne s'accumule pas au-delà de 0,2 s de débit : pas de rafale après une pause
            _credit = Math.Min(_credit + (maintenant - _derniereMaj) * _octetsParSeconde, _octetsParSeconde * 0.2 + n);
            _derniereMaj = maintenant;
            if (_credit >= n) { _credit -= n; return; }
            double attente = (n - _credit) / _octetsParSeconde;
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(attente, 0.001)), jeton);
        }
    }

    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken jeton) =>
        WriteAsync(buffer.AsMemory(offset, count), jeton).AsTask();
    public override void Flush() => _interne.Flush();
    public override Task FlushAsync(CancellationToken jeton) => _interne.FlushAsync(jeton);
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => Ecrits; set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

/// <summary>
/// Tube nommé par lequel l'application fournit les données à udp-sender (option --file).
/// Windows : \\.\pipe\nom ; Linux (tests) : un fichier FIFO.
/// </summary>
internal sealed class TubeEmission : IDisposable
{
    private readonly NamedPipeServerStream? _tubeWindows;
    private readonly string? _fifo;

    public TubeEmission()
    {
        string nom = "udpcastgui-" + Guid.NewGuid().ToString("N")[..12];
        if (OperatingSystem.IsWindows())
        {
            _tubeWindows = new NamedPipeServerStream(nom, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
                                                     PipeOptions.Asynchronous, 0, 1 << 20);
            Chemin = @"\\.\pipe\" + nom;
        }
        else
        {
            _fifo = Path.Combine(Path.GetTempPath(), nom + ".fifo");
            if (mkfifo(_fifo, 0x180 /* 0600 */) != 0) throw new IOException("mkfifo impossible");
            Chemin = _fifo;
        }
    }

    /// <summary>Valeur à passer à udp-sender avec --file.</summary>
    public string Chemin { get; }

    /// <summary>
    /// Attend qu'udp-sender ouvre le tube, puis renvoie le flux d'écriture.
    /// udp-sender n'ouvre son fichier qu'au DÉBUT du transfert, une fois ses récepteurs réunis
    /// (--min-receivers, --max-wait ou « Démarrer maintenant ») : l'attente n'a donc pas de délai,
    /// elle s'arrête seulement si udp-sender se termine ou si la diffusion est arrêtée.
    /// </summary>
    public async Task<Stream> AttendreConnexion(Task finProcessus, CancellationToken jeton)
    {
        if (_tubeWindows != null)
        {
            using var annule = CancellationTokenSource.CreateLinkedTokenSource(jeton);
            var connexion = _tubeWindows.WaitForConnectionAsync(annule.Token);
            var premier = await Task.WhenAny(connexion, finProcessus);
            if (premier != connexion)
            {
                annule.Cancel();
                throw new IOException("udp-sender n'a pas ouvert le tube de données");
            }
            await connexion;
            return _tubeWindows;
        }
        // Linux : l'ouverture en écriture bloque jusqu'à ce que le lecteur ouvre la FIFO
        var ouverture = Task.Run(() => (Stream)new FileStream(_fifo!, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1, false));
        var gagnant = await Task.WhenAny(ouverture, finProcessus);
        if (gagnant != ouverture)
        {
            // débloque l'ouverture en attente, puis abandonne
            try { using var l = new FileStream(_fifo!, FileMode.Open, FileAccess.Read); } catch (IOException) { }
            throw new IOException("udp-sender n'a pas ouvert le tube de données");
        }
        return await ouverture;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int mkfifo(string path, uint mode);

    public void Dispose()
    {
        try { _tubeWindows?.Dispose(); } catch (IOException) { }
        if (_fifo != null) try { File.Delete(_fifo); } catch (IOException) { }
    }
}

/// <summary>Profils de compression proposés dans le serveur.</summary>
public enum ProfilCompression
{
    Aucune = 0,
    /// <summary>gzip niveau 1 : le plus rapide, déjà efficace sur les zones vides des VHDX.</summary>
    Rapide = 1,
    /// <summary>gzip niveau 6 : un peu plus compact, environ 3 fois plus de calcul.</summary>
    Equilibre = 2,
    /// <summary>gzip niveau 9 : le plus compact, très gourmand (réservé aux réseaux lents).</summary>
    Maximal = 3,
}

/// <summary>
/// Compression gzip sur plusieurs cœurs, à la manière de pigz : le fichier est découpé en morceaux
/// de 4 Mo, chaque morceau devient un « membre » gzip complet compressé sur son propre cœur, et les
/// membres sont écrits dans l'ordre. Un flux de membres gzip concaténés est un fichier gzip valide :
/// GZipStream côté client le décompresse sans rien changer.
/// </summary>
internal static class CompresseurParallele
{
    public const int TailleMorceau = 4 << 20;

    public static CompressionLevel Niveau(ProfilCompression p) => p switch
    {
        ProfilCompression.Equilibre => CompressionLevel.Optimal,
        ProfilCompression.Maximal => CompressionLevel.SmallestSize,
        _ => CompressionLevel.Fastest,
    };

    /// <summary>Nombre de cœurs utilisés : tous sauf un (laissé au système et à l'envoi réseau), au moins 1.</summary>
    public static int CoeursAuto => Math.Max(1, Environment.ProcessorCount - 1);

    /// <summary>
    /// Lit <paramref name="source"/>, met à jour <paramref name="sha"/> avec les données d'origine,
    /// écrit les données compressées dans <paramref name="sortie"/> et signale la progression
    /// (octets d'origine dont la version compressée est déjà écrite).
    /// </summary>
    public static async Task Copier(Stream source, IncrementalHash sha, Stream sortie, ProfilCompression profil,
                                    int coeurs, Action<long> avancer, CancellationToken jeton)
    {
        var niveau = Niveau(profil);
        coeurs = Math.Max(1, coeurs);
        // Jeton propre à cette copie : si l'écriture échoue (udp-sender arrêté, tube cassé), il est annulé
        // pour que la lecture, bloquée sur une file pleine que plus personne ne vide, s'arrête elle aussi
        // et libère les threads de compression et les morceaux en mémoire.
        using var arret = CancellationTokenSource.CreateLinkedTokenSource(jeton);
        var jetonLecture = arret.Token;
        // File d'attente ordonnée : au plus 2 morceaux par cœur en mémoire (≈ 8 Mo × cœurs)
        var file = Channel.CreateBounded<Task<(byte[] Donnees, int Longueur, int Origine)>>(coeurs * 2);
        // Travaux de compression, exécutés par des threads dédiés en priorité BASSE : la compression
        // prend le temps processeur restant, sans retarder l'interface ni les échanges réseau.
        var travaux = Channel.CreateBounded<(byte[] Morceau, int Taille, TaskCompletionSource<(byte[], int, int)> Resultat)>(coeurs * 2);
        for (int i = 0; i < coeurs; i++)
            new Thread(() =>
            {
                while (travaux.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
                    while (travaux.Reader.TryRead(out var t))
                    {
                        try { t.Resultat.SetResult(Compresser(t.Morceau, t.Taille, niveau)); }
                        catch (Exception e) { t.Resultat.SetException(e); }
                    }
            }) { Name = $"Udpcast - compression {i + 1}", IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();

        var lecture = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var morceau = new byte[TailleMorceau];
                    int n = 0, lu;
                    while (n < morceau.Length && (lu = await source.ReadAsync(morceau.AsMemory(n), jetonLecture)) > 0) n += lu;
                    if (n == 0) break;
                    sha.AppendData(morceau, 0, n);
                    var resultat = new TaskCompletionSource<(byte[], int, int)>(TaskCreationOptions.RunContinuationsAsynchronously);
                    // Le travail d'abord, puis sa place dans l'ordre d'écriture : tout résultat attendu
                    // par l'écrivain a donc forcément été confié à un thread de compression.
                    await travaux.Writer.WriteAsync((morceau, n, resultat), jetonLecture);
                    await file.Writer.WriteAsync(resultat.Task, jetonLecture);
                    if (n < morceau.Length) break;   // fin du fichier
                }
                file.Writer.Complete();
            }
            catch (Exception e)
            {
                file.Writer.Complete(e);
            }
            finally
            {
                travaux.Writer.TryComplete();   // les threads de compression s'arrêtent
            }
        }, CancellationToken.None);   // jamais annulée avant d'avoir démarré : son finally arrête toujours les threads

        long faits = 0;
        try
        {
            await foreach (var tache in file.Reader.ReadAllAsync(jeton))
            {
                var (donnees, longueur, origine) = await tache;
                await sortie.WriteAsync(donnees.AsMemory(0, longueur), jeton);
                faits += origine;
                avancer(faits);
            }
        }
        catch
        {
            arret.Cancel();
            try { await lecture; } catch { }   // l'erreur d'écriture est celle qui compte
            throw;
        }
        await lecture;
    }

    private static (byte[], int, int) Compresser(byte[] morceau, int taille, CompressionLevel niveau)
    {
        var ms = new MemoryStream(taille / 2 + 1024);
        using (var gz = new GZipStream(ms, niveau, leaveOpen: true))
            gz.Write(morceau, 0, taille);
        return (ms.GetBuffer(), (int)ms.Length, taille);
    }
}
