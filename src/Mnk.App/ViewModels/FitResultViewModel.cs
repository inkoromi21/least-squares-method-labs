using System.ComponentModel;
using Mnk.App.Models;
using Mnk.App.Resources;
using Mnk.App.Services.Formatting;

namespace Mnk.App.ViewModels;

public sealed class FitResultViewModel : INotifyPropertyChanged
{
    private readonly FitResult fit;

    internal FitResultViewModel(FitResult fit, int decimalPlaces, bool isVisible)
    {
        this.fit = fit;
        Title = fit.Kind switch
        {
            FitKind.Linear => "Линейная функция",
            FitKind.Quadratic => "Квадратичная функция",
            FitKind.Cubic => "Кубическая функция",
            FitKind.Exponential => "Экспоненциальная функция",
            _ => throw new ArgumentOutOfRangeException(nameof(fit))
        };
        ErrorMessage = fit.HasModel ? null : fit.Status switch
        {
            FitStatus.InsufficientData => "Недостаточно точек с различными X.",
            FitStatus.InvalidData => "Некорректные исходные данные.",
            FitStatus.RankDeficient or FitStatus.NonUniqueSolution => "Коэффициенты неоднозначны.",
            FitStatus.NumericalLimit => "Достигнут предел числовой точности.",
            FitStatus.SearchLimit => "Достигнута граница поиска.",
            FitStatus.NoConvergence => "Не удалось уточнить решение.",
            _ => "Не удалось рассчитать функцию."
        };
        FormatEquation(decimalPlaces);
        IsVisible = fit.HasModel && isVisible;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public FitKind Kind => fit.Kind;
    public string Title { get; }
    public string Color => GetColor(Kind);
    public string? Equation { get; private set; }
    public bool HasModel => fit.HasModel;
    public string? ErrorMessage { get; }
    public string? DisplayText => Equation ?? ErrorMessage;
    public bool IsVisible { get; private set; }

    public static string GetColor(FitKind kind)
    {
        var color = PlotColors.ForFit(kind);
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    internal void FormatEquation(int decimalPlaces)
    {
        if (HasModel)
        {
            Equation = EquationFormatter.Format(fit, decimalPlaces);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Equation)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayText)));
        }
    }

    internal void SetVisibility(bool isVisible)
    {
        bool visible = HasModel && isVisible;
        if (visible != IsVisible)
        {
            IsVisible = visible;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsVisible)));
        }
    }
}
