using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Mnk.App.Models;
using Mnk.App.Services.Data;

namespace Mnk.App.Views;

public partial class GeneratePointsWindow : Window
{
    public GeneratePointsWindow()
    {
        InitializeComponent();
        DialogPlacement.KeepOnOwnerMonitor(this);
    }

    public PointGenerationOptions? Options { get; private set; }

    private void OnGenerate(object sender, RoutedEventArgs args)
    {
        if (!int.TryParse(CountText.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)
            || count is < 1 or > DataLimits.MaxPointCount)
        {
            ShowError(CountText, $"Введите целое количество точек от 1 до {DataLimits.MaxPointCount}.");
            return;
        }

        if (!TryReadBound(MinXText, "Минимальный X", out double minX)
            || !TryReadBound(MaxXText, "Максимальный X", out double maxX)
            || !TryReadBound(MinYText, "Минимальный Y", out double minY)
            || !TryReadBound(MaxYText, "Максимальный Y", out double maxY))
        {
            return;
        }

        if (minX > maxX)
        {
            ShowError(MinXText, "Минимальный X должен быть не больше максимального X.");
            return;
        }

        if (minY > maxY)
        {
            ShowError(MinYText, "Минимальный Y должен быть не больше максимального Y.");
            return;
        }

        Options = new PointGenerationOptions(count, minX, maxX, minY, maxY);
        DialogResult = true;
    }

    private bool TryReadBound(TextBox field, string label, out double value)
    {
        if (NumericInputParser.TryParse(field.Text, out value))
        {
            return true;
        }

        ShowError(field, $"Введите конечное число в поле «{label}».");
        return false;
    }

    private void ShowError(TextBox field, string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        field.Focus();
        field.SelectAll();
    }
}
