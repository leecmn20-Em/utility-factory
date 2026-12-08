using System.IO;
using System.Windows;

namespace BomEditor;

public partial class App : Application
{
    private void Start(object sender, StartupEventArgs e)
    {
        var appFolder = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var folder = e.Args is ["--folder", var requestedFolder] ? requestedFolder :
            string.Equals(Path.GetFileName(appFolder), ".bom-editor", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(appFolder) ?? appFolder
                : appFolder;

        MainWindow = new MainWindow(folder);
        MainWindow.Show();
    }
}
