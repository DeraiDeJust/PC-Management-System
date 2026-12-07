using System.Windows;

namespace CafeManagement.Client.Views;

public partial class AdminPinWindow : Window
{
    public string Pin { get; private set; } = string.Empty;

    public AdminPinWindow()
    {
        InitializeComponent();
        PinBox.Focus();
    }

    private void BtnUnlock_Click(object sender, RoutedEventArgs e)
    {
        Pin = PinBox.Password;
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

