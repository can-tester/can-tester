using System.Windows;

namespace CanReaderFD.App.Views;

public partial class DescriptionWindow : Window
{
    /// <summary>Wpisany opis (null, gdy anulowano).</summary>
    public string? Description { get; private set; }

    public DescriptionWindow(string path)
    {
        InitializeComponent();
        PathText.Text = path;
        Loaded += (_, _) => DescBox.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Description = string.IsNullOrWhiteSpace(DescBox.Text) ? null : DescBox.Text.Trim();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
