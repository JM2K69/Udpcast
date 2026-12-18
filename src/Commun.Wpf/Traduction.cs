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
        NommerElements(choix);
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

    /// <summary>
    /// Liste de paires clé/valeur : chaque élément est nommé par sa valeur pour les lecteurs d'écran (sinon il est
    /// lu « [fr, Français] »).
    /// </summary>
    public static void NommerElements(ComboBox choix)
    {
        var style = new Style(typeof(ComboBoxItem), choix.TryFindResource(typeof(ComboBoxItem)) as Style);
        style.Setters.Add(new Setter(System.Windows.Automation.AutomationProperties.NameProperty, new System.Windows.Data.Binding("Value")));
        choix.ItemContainerStyle = style;
    }
}
