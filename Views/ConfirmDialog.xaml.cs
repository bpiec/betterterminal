using System.Windows;

namespace BetterTerminal.Views;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string confirmText)
    {
        InitializeComponent();
        Title            = title;
        MessageText.Text = message;
        OkButton.Content = confirmText;
    }

    private void OkButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>Shows the dialog over <paramref name="owner"/> and returns true only if confirmed.</summary>
    public static bool Ask(Window owner, string title, string message, string confirmText)
        => new ConfirmDialog(title, message, confirmText) { Owner = owner }.ShowDialog() == true;
}
