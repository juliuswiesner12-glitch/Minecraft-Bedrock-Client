using System.Windows;
using System.Windows.Controls;
using BedrockClient.Modules.Account.ViewModels;

namespace BedrockClient.Modules.Account.Views;

/// <summary>Ansicht der Konto-Seite.</summary>
/// <remarks>
/// Einzige Logik hier: die Passwortfelder. <c>PasswordBox.Password</c> lässt sich in WPF absichtlich nicht
/// binden (damit Passwörter nicht versehentlich irgendwo landen). Deshalb wird es hier von Hand an das
/// ViewModel weitergegeben – und auf dessen Wunsch wieder geleert.
/// </remarks>
public partial class AccountView : UserControl
{
    private AccountViewModel? _viewModel;

    public AccountView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PasswordsCleared -= OnPasswordsCleared;
        }

        _viewModel = e.NewValue as AccountViewModel;

        if (_viewModel is not null)
        {
            _viewModel.PasswordsCleared += OnPasswordsCleared;
        }
    }

    private void OnPasswordsCleared(object? sender, EventArgs e)
    {
        SignInPassword.Clear();
        RegisterPassword.Clear();
        RegisterPasswordRepeat.Clear();
    }

    private void OnSignInPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.Password = SignInPassword.Password;
        }
    }

    private void OnRegisterPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.Password = RegisterPassword.Password;
        }
    }

    private void OnRegisterPasswordRepeatChanged(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PasswordRepeat = RegisterPasswordRepeat.Password;
        }
    }
}
