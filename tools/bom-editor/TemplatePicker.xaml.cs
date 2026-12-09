using System.IO;
using System.Windows;

namespace BomEditor;

public partial class TemplatePicker : Window
{
    internal TemplatePicker(string folder, IEnumerable<string> names, bool editingName)
    {
        InitializeComponent();
        Title = editingName ? "현재 열을 양식으로 저장" : "새 BOM";
        ConfirmButton.Content = editingName ? "저장" : "만들기";
        FolderLabel.Text = Path.Combine(folder, BomTemplates.FileName);
        TemplateBox.IsEditable = editingName;
        TemplateBox.ItemsSource = names;
        if (!editingName) TemplateBox.SelectedIndex = 0;
        Loaded += (_, _) => TemplateBox.Focus();
    }

    internal int Choice => TemplateBox.SelectedIndex;
    internal string TemplateName => TemplateBox.Text.Trim();

    private void Confirm(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TemplateName))
        {
            ErrorLabel.Text = "양식 이름을 입력해 주세요.";
            return;
        }
        DialogResult = true;
    }
}
