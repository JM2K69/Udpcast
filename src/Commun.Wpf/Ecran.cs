using System.Windows;
using System.Windows.Controls;

namespace Udpcast.Wpf;

/// <summary>Taille de fenêtre adaptée à l'écran.</summary>
public static class Ecran
{
    /// <summary>
    /// Réduit la taille de départ de la fenêtre à la zone utile de l'écran (barre des tâches exclue) : à 150 % en
    /// 1920×1080, il ne reste qu'environ 1280×690, et une fenêtre plus grande avait sa barre de titre ou son bas hors
    /// de l'écran. Le contenu défile s'il ne tient plus.
    /// </summary>
    public static void Ajuster(Window fenetre, ScrollViewer defilement, FrameworkElement contenu)
    {
        // Dans un ScrollViewer, le contenu reçoit une hauteur infinie et ses lignes « * » ne se partagent plus la
        // place : il prend la hauteur visible, et ne défile que sous sa hauteur minimale
        defilement.SizeChanged += (_, _) =>
            contenu.Height = Math.Max(0, defilement.ActualHeight - contenu.Margin.Top - contenu.Margin.Bottom);
        var zone = SystemParameters.WorkArea;
        fenetre.Width = Math.Min(fenetre.Width, zone.Width);
        fenetre.Height = Math.Min(fenetre.Height, zone.Height);
        fenetre.MinWidth = Math.Min(fenetre.MinWidth, zone.Width);
        fenetre.MinHeight = Math.Min(fenetre.MinHeight, zone.Height);
    }
}
