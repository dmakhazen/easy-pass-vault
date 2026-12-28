using EasyPassVault.Core;

/// <summary>The language before anything was chosen: English for a new user, Russian where the program was already in use.</summary>
internal static class FirstStartTests
{
    public static void Run(string root)
    {
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        string file = Path.Combine(root, "first-start.json");
        Check(FirstStart.Load(file) == new WindowLayout { Language = "en" } && !File.Exists(file), "The first start is not in English, or it writes the file");
        Check(WindowLayoutStore.Save(file, FirstStart.Load(file)) && FirstStart.Load(file).Language == "en", "English of the first start was not kept");
        foreach (string content in (string[])["{}", "{ \"Width\": 1200 }", "", "damaged"])
        {
            File.WriteAllText(file, content);
            Check(FirstStart.Load(file).Language is null, "A settings file without a language got one: " + content);
        }
        Check(WindowLayoutStore.Save(file, new WindowLayout { Language = "ar" }) && FirstStart.Load(file).Language == "ar", "The chosen language was lost");
        Check(StartLinks.Source == "https://" + StartLinks.SourceShown && StartLinks.Format == "https://" + StartLinks.FormatShown, "A hint shows another address than the link opens");
    }
}
