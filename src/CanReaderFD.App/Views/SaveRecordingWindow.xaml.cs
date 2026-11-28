using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CanReaderFD.App.Views;

public enum SaveAction { None, Save, SaveAndSend }

public partial class SaveRecordingWindow : Window
{
    private string _currentDir = "";
    private bool _ignoreDriveChange;

    public SaveAction Action { get; private set; } = SaveAction.None;
    public string FullPath { get; private set; } = "";
    public string Opis { get; private set; } = "";

    private sealed class Entry
    {
        public string Name { get; init; } = "";
        public string FullPath { get; init; } = "";
        public bool IsFolder { get; init; }
        public string Icon => IsFolder ? "📁" : "📄";
    }

    public SaveRecordingWindow(string startDir, string defaultFileName)
    {
        InitializeComponent();
        FileNameBox.Text = defaultFileName;

        foreach (var d in DriveInfo.GetDrives())
        {
            try { if (d.IsReady) DriveBox.Items.Add(d.Name); } catch { }
        }

        string dir = Directory.Exists(startDir)
            ? startDir
            : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Loaded += (_, _) => { Navigate(dir); Validate(this, null!); };
    }

    private void Navigate(string dir)
    {
        try
        {
            var di = new DirectoryInfo(dir);
            if (!di.Exists) return;
            _currentDir = di.FullName;
            PathBox.Text = _currentDir;

            // Zaznacz dysk w ComboBox (bez wywolania nawigacji).
            string? root = Path.GetPathRoot(_currentDir);
            if (root is not null)
            {
                _ignoreDriveChange = true;
                foreach (var item in DriveBox.Items)
                    if (string.Equals(item?.ToString(), root, StringComparison.OrdinalIgnoreCase)) { DriveBox.SelectedItem = item; break; }
                _ignoreDriveChange = false;
            }

            var list = new List<Entry>();
            foreach (var sub in SafeDirs(di))
                list.Add(new Entry { Name = sub.Name, FullPath = sub.FullName, IsFolder = true });
            foreach (var f in SafeFiles(di, "*.trc"))
                list.Add(new Entry { Name = f.Name, FullPath = f.FullName, IsFolder = false });

            EntryList.ItemsSource = list;
        }
        catch { /* brak dostepu - zostajemy gdzie bylismy */ }
    }

    private static IEnumerable<DirectoryInfo> SafeDirs(DirectoryInfo di)
    {
        try { return di.GetDirectories().Where(d => (d.Attributes & FileAttributes.Hidden) == 0).OrderBy(d => d.Name); }
        catch { return Enumerable.Empty<DirectoryInfo>(); }
    }

    private static IEnumerable<FileInfo> SafeFiles(DirectoryInfo di, string pattern)
    {
        try { return di.GetFiles(pattern).OrderBy(f => f.Name); }
        catch { return Enumerable.Empty<FileInfo>(); }
    }

    private void Drive_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ignoreDriveChange) return;
        if (DriveBox.SelectedItem is string root) Navigate(root);
    }

    private void Up_Click(object sender, RoutedEventArgs e)
    {
        var parent = Directory.GetParent(_currentDir);
        if (parent is not null) Navigate(parent.FullName);
    }

    private void Path_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Directory.Exists(PathBox.Text)) Navigate(PathBox.Text);
    }

    private void Entry_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EntryList.SelectedItem is not Entry entry) return;
        if (entry.IsFolder) Navigate(entry.FullPath);
        else FileNameBox.Text = Path.GetFileNameWithoutExtension(entry.Name); // wybierz istniejacą nazwę
    }

    private void Validate(object sender, TextChangedEventArgs e)
    {
        bool ok = !string.IsNullOrWhiteSpace(FileNameBox.Text) && !string.IsNullOrWhiteSpace(OpisBox.Text);
        if (SaveBtn is not null) SaveBtn.IsEnabled = ok;
        if (SendBtn is not null) SendBtn.IsEnabled = ok;
        if (HintText is not null)
            HintText.Text = ok ? "Gotowe — „Zapisz” (tylko dysk) lub „Zapisz/Wyślij” (dysk + FTP)."
                               : "Wpisz nazwę pliku i opis, aby zapisać.";
    }

    private bool Finish(SaveAction action)
    {
        string name = FileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(OpisBox.Text)) return false;
        if (!name.EndsWith(".trc", StringComparison.OrdinalIgnoreCase)) name += ".trc";
        if (!Directory.Exists(_currentDir)) { HintText.Text = "Wybierz istniejący folder zapisu."; return false; }

        FullPath = Path.Combine(_currentDir, name);
        Opis = OpisBox.Text.Trim();
        Action = action;
        DialogResult = true;
        return true;
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Finish(SaveAction.Save);
    private void Send_Click(object sender, RoutedEventArgs e) => Finish(SaveAction.SaveAndSend);
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
