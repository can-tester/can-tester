using System.Globalization;
using System.Windows;
using CanReaderFD.App.Settings;

namespace CanReaderFD.App.Views;

public partial class FtpConfigWindow : Window
{
    public FtpSettings Result { get; private set; } = new();

    public FtpConfigWindow(FtpSettings? existing = null)
    {
        InitializeComponent();
        if (existing is not null)
        {
            HostBox.Text = existing.Host;
            PortBox.Text = existing.Port.ToString(CultureInfo.InvariantCulture);
            UserBox.Text = existing.User;
            PassBox.Password = existing.Password;
            DirBox.Text = existing.RemoteDir;
            NickBox.Text = existing.Nick;
            PassiveCheck.IsChecked = existing.Passive;
            TlsCheck.IsChecked = existing.UseTls;
        }
        Loaded += (_, _) => HostBox.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(HostBox.Text)) { Err("Podaj host serwera FTP."); return; }
        if (string.IsNullOrWhiteSpace(UserBox.Text)) { Err("Podaj nazwę użytkownika."); return; }
        if (!int.TryParse(PortBox.Text.Trim(), out int port) || port <= 0 || port > 65535) { Err("Port musi być liczbą 1–65535."); return; }

        Result = new FtpSettings
        {
            Host = HostBox.Text.Trim(),
            Port = port,
            User = UserBox.Text.Trim(),
            Password = PassBox.Password,
            RemoteDir = string.IsNullOrWhiteSpace(DirBox.Text) ? "/" : DirBox.Text.Trim(),
            Nick = NickBox.Text.Trim(),
            Passive = PassiveCheck.IsChecked == true,
            UseTls = TlsCheck.IsChecked == true,
        };
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Err(string m) => ErrText.Text = m;
}
