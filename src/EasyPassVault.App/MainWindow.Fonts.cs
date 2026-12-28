using System.Windows.Threading;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The font of the interface: kept in the settings file, used by all windows at once. The list to choose from is FontPicker.
public partial class MainWindow
{
    private void InitFont()
    {
        UiFonts.Follow(this);
        UiFonts.Apply(layout.Font);
    }

    /// <summary>For the window "Language and appearance". What is chosen there acts and is remembered at once.</summary>
    internal FontPicker CreateFontPicker()
    {
        var picker = new FontPicker(layout.Font, T);
        picker.Chosen += SetFont;
        return picker;
    }

    private void SetFont(string name)
    {
        layout = layout with { Font = FontNames.Known(name) };
        UiFonts.Apply(layout.Font);
        WindowLayoutStore.Save(layoutPath, layout);
        // What was measured or drawn with the former font, after the new one has been laid out.
        Dispatcher.BeginInvoke(FitToFont, DispatcherPriority.Loaded);
    }

    private void FitToFont()
    {
        FitTextTools();
        markupView?.Update();
        PlaceChanges();
        PlaceSettings();
        PlaceCopyBox();
    }
}
