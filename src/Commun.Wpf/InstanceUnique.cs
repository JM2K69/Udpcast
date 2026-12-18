// Fichier partagé par les deux applications WPF (inclus par lien dans chaque .csproj).
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Udpcast.Wpf;

/// <summary>
/// Une seule instance de chaque application par poste : deux serveurs se disputeraient le port des états
/// (le second n'entend aucun poste) et deux clients s'arrêteraient mutuellement leur udp-receiver.
/// </summary>
public static class InstanceUnique
{
    private static Mutex? _verrou;   // gardé pendant toute la vie du processus

    /// <summary>
    /// Après un refus : la fenêtre de l'autre instance a été ramenée au premier plan. Faux si elle est dans une autre
    /// session Windows, lancée par une tâche planifiée, ou encore en démarrage : il faut alors le dire.
    /// </summary>
    public static bool AutreRamenee { get; private set; }

    /// <summary>
    /// Renvoie true si aucune autre instance n'est ouverte. Sinon, ramène éventuellement sa fenêtre au premier plan
    /// et renvoie false : l'appelant doit alors se fermer.
    /// </summary>
    public static bool Prendre(string application, bool ramenerAutre = true)
    {
        bool premiere;
        try
        {
            // « Global\ » : vaut aussi pour les autres sessions Windows du poste, qui partagent les mêmes ports
            _verrou = new Mutex(true, @"Global\UdpcastGui." + application, out premiere);
        }
        catch (UnauthorizedAccessException)
        {
            premiere = false;   // verrou créé par un autre compte connecté sur le poste
        }
        if (premiere) return true;

        _verrou?.Dispose();
        _verrou = null;
        AutreRamenee = ramenerAutre && RamenerAutre();
        return false;
    }

    private static bool RamenerAutre()
    {
        using var moi = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName(moi.ProcessName))
        {
            using (p)
            {
                if (p.Id == moi.Id || p.MainWindowHandle == IntPtr.Zero) continue;
                if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9);   // SW_RESTORE
                SetForegroundWindow(p.MainWindowHandle);
                return true;
            }
        }
        return false;
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr fenetre);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr fenetre, int commande);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr fenetre);
}
