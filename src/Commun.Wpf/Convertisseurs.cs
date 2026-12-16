// Fichier partagé par les deux applications WPF (inclus par lien dans chaque .csproj).
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Udpcast.Wpf;

/// <summary>Inverse un booléen (pour les boutons radio liés à une même propriété).</summary>
public sealed class Inverse : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b ? !b : value;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b ? !b : value;
}

/// <summary>true → Visible, false → Collapsed (ou l'inverse avec ConverterParameter=inverse).</summary>
public sealed class Visible : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool v = value switch { bool b => b, int n => n != 0, null => false, _ => true };
        if (parameter is "inverse") v = !v;
        return v ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>true → opacité réduite (élément terminé, grisé), false → opacité normale.</summary>
public sealed class Attenuer : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? 0.5 : 1.0;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
