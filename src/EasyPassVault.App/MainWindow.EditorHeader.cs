using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The two lines above an open item. First: the title, which is its own input field. Second: the folder and, for a text
// file, the buttons for its text; an entry keeps them next to "Note". Nothing here changes the draft.
public partial class MainWindow
{
    private bool historyNameShown = true;
    private const double MinFileTextHeight = 280, MinNoteHeight = 92;
    // Under the text of a file: the title "Attachments" with its margins, so it is seen without scrolling.
    private const double AttachmentsTitleRoom = 54;

    /// <summary>The buttons for the text move to the line where the open item has them.</summary>
    private void PlaceTextTools()
    {
        bool file = draft?.Kind == ItemKind.Text;
        Border host = file ? FileToolsHost : NoteToolsHost, other = file ? NoteToolsHost : FileToolsHost;
        if (host.Child is null) { other.Child = null; host.Child = TextToolsBox; }
        // "History" is always in the second line of the header: among the tools of a file, before "?", or alone for an entry.
        if (file == ReferenceEquals(EntryHistoryHost.Child, HistoryButton))
        {
            if (file) { EntryHistoryHost.Child = null; TextTools.Children.Insert(TextTools.Children.IndexOf(MarkupHelpButton), HistoryButton); }
            else { TextTools.Children.Remove(HistoryButton); EntryHistoryHost.Child = HistoryButton; }
        }
        NoteLine.Visibility = file ? Visibility.Collapsed : Visibility.Visible;
        TextHost.Margin = JsonView.Margin = new Thickness(0, file ? 8 : 0, 0, 0);
        AutomationProperties.SetName(TextField, T(file ? "Содержимое файла" : "Заметка"));
        FitTextTools();
        FitTextHeight();
    }

    private void TextToolsHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) FitTextTools();
    }

    /// <summary>
    /// With long names or in a narrow window the names give way: first "Heading" and "Divider", which keep their signs,
    /// then "Date", which keeps its clock. All the names stay in the tooltips.
    /// </summary>
    private void FitTextTools()
    {
        bool file = FileToolsHost.Child is not null;
        double room = (file ? FolderLine : NoteLine).ActualWidth;
        // At least this much is left for the folder with its icon, or for the word "Note".
        double free = room - (file ? 128 : 70) * UiFonts.Wider - (UiFonts.IsDefault ? 0 : 8);
        foreach (var (date, others, history) in new[] { (true, true, true), (true, false, true), (false, false, true), (false, false, false) })
        {
            historyNameShown = history || !file;
            UpdateHistoryState();
            ExpiryLabel.Text = date ? " " + T("Срок") : "";
            HeadingLabel.Text = others ? " " + T("Заголовок") : "";
            DividerLabel.Text = others ? " " + T("Разделитель") : "";
            if (room <= 0) return;
            Remeasure(TextToolsBox);
            TextToolsBox.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (TextToolsBox.DesiredSize.Width <= free) return;
        }

        // A changed text marks only itself: without this the box would answer with its previous width.
        static void Remeasure(DependencyObject parent)
        {
            (parent as UIElement)?.InvalidateMeasure();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) Remeasure(VisualTreeHelper.GetChild(parent, i));
        }
    }

    private void EditorHeaderSizeChanged(object sender, SizeChangedEventArgs e) => FitTextHeight();

    /// <summary>The text of a file takes all the height that is left; a longer text makes the field grow as before.</summary>
    private void FitTextHeight()
    {
        if (draft?.Kind != ItemKind.Text) { TextField.MinHeight = MinNoteHeight; return; }
        double free = EditorScroll.ActualHeight - EditorFields.Margin.Top - EditorHeader.ActualHeight - TextHost.Margin.Top - AttachmentsTitleRoom;
        TextField.MinHeight = JsonView.Height = Math.Max(MinFileTextHeight, Math.Floor(free));
    }

    /// <summary>The whole title and the whole folder path are in the tooltips: both may be cut in the two lines.</summary>
    private void UpdateTitleHint()
    {
        string hint = T("Нажмите, чтобы переименовать");
        TitleField.ToolTip = string.IsNullOrWhiteSpace(draft?.Title) ? hint : draft.Title + "\n" + hint;
        ItemFolder.ToolTip = (ItemFolder.SelectedItem as FolderInfo)?.Name;
    }
}
