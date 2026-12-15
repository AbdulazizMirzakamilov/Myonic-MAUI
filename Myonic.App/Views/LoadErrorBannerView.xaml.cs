using System.Windows.Input;
using Microsoft.Maui.Controls;

namespace Myonic.Views;

public partial class LoadErrorBannerView : ContentView
{
    public static readonly BindableProperty HasErrorProperty =
        BindableProperty.Create(
            nameof(HasError),
            typeof(bool),
            typeof(LoadErrorBannerView),
            false);

    public static readonly BindableProperty ErrorMessageProperty =
        BindableProperty.Create(
            nameof(ErrorMessage),
            typeof(string),
            typeof(LoadErrorBannerView),
            string.Empty);

    public static readonly BindableProperty RetryCommandProperty =
        BindableProperty.Create(
            nameof(RetryCommand),
            typeof(ICommand),
            typeof(LoadErrorBannerView),
            default(ICommand));

    public bool HasError
    {
        get => (bool)GetValue(HasErrorProperty);
        set => SetValue(HasErrorProperty, value);
    }

    public string ErrorMessage
    {
        get => (string)GetValue(ErrorMessageProperty);
        set => SetValue(ErrorMessageProperty, value);
    }

    public ICommand? RetryCommand
    {
        get => (ICommand?)GetValue(RetryCommandProperty);
        set => SetValue(RetryCommandProperty, value);
    }

    public LoadErrorBannerView()
    {
        InitializeComponent();
    }
}
