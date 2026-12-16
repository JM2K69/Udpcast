// Fichier partagé par les deux applications WPF.
using System.Windows;
using System.Windows.Controls;
using Udpcast.Core;

namespace Udpcast.Wpf;

/// <summary>
/// Publie chaque texte de la table de traduction (Udpcast.Core.L) comme ressource « T.clé » de l'application.
/// Le XAML les utilise avec {DynamicResource T.clé} : au changement de langue, tout l'écran se met à jour.
/// </summary>
public static class Traduction
{
    public static void Installer()
    {
        Appliquer();
        L.Changee += () => Application.Current.Dispatcher.Invoke(Appliquer);
    }

    private static void Appliquer()
    {
        var res = Application.Current.Resources;
        foreach (var cle in L.Cles) res["T." + cle] = L.T(cle);
    }

    /// <summary>Prépare la liste « Français / English » et change la langue quand on choisit.</summary>
    public static void BrancherChoix(ComboBox choix, Action apresChangement)
    {
        choix.ItemsSource = new[] { new KeyValuePair<string, string>("fr", "Français"), new KeyValuePair<string, string>("en", "English") };
        choix.DisplayMemberPath = "Value";
        choix.SelectedValuePath = "Key";
        choix.SelectedValue = L.Langue;
        choix.SelectionChanged += (_, _) =>
        {
            if (choix.SelectedValue is string code && code != L.Langue)
            {
                L.Definir(code);
                apresChangement();
            }
        };
    }
}
