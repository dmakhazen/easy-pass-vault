using System.Windows.Controls;
using System.Windows.Input;
using EasyPassVault.Core;

/// <summary>Random work with six items. Every text carries the mark of its item, so a foreign or a lost text is seen at once.</summary>
internal static class UndoStress
{
    public static void Run(Ui ui, int seed, int steps)
    {
        var random = new Random(seed);
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false };
        var vault = ui.Create($"undo-{seed}.kdbx");
        string folder = vault.Folders[1].Id;
        var ids = Enumerable.Range(0, 6).Select(_ => Ui.NewId()).ToArray();
        string M(int i) => $"<{(char)('A' + i)}{seed}>";
        VaultItem Make(int i) => new(ids[i], folder, i < 3 ? ItemKind.Login : ItemKind.Text, M(i) + "t", i < 3 ? M(i) + "l" : "", i < 3 ? M(i) + "p" : "", i < 3 ? M(i) + "u" : "", M(i) + "n");
        vault.SaveChanges(new() { Items = [.. Enumerable.Range(0, 6).Select(Make)] });
        ui.Open(vault); ui.Call("ShowItem", ids[0]); ui.Shot("undo-start");
        TextBox Box(string name) => ui.Control<TextBox>(name);
        string[] login = ["TitleField", "LoginField", "SiteField", "TextField", "VisiblePassword"], text = ["TitleField", "TextField"];
        string[] all = ["TitleField", "LoginField", "SiteField", "TextField", "VisiblePassword", "Search"];
        int undone = 0, current = 0; var log = new Queue<string>();
        string Values(VaultItem x) => string.Join("\u0001", x.Title, x.Login, x.Password, x.Site, x.Text);
        Dictionary<string, string> Pending() => ((Dictionary<string, (VaultItem Item, VaultItem? Original)>)ui.Get("pendingItems")!).ToDictionary(e => e.Key, e => Values(e.Value.Item));
        void Check(string what)
        {
            log.Enqueue(what); if (log.Count > 8) log.Dequeue();
            string Trail() => string.Join(" > ", log);
            void Own(int i, string where, string value)
            {
                for (int k = 0; k < 6; k++) if (k != i && value.Contains(M(k))) throw new Exception($"FOREIGN text of {M(k)} in {where} of {M(i)}: {Trail()}");
                if (!value.Contains(M(i))) throw new Exception($"LOST text in {where} of {M(i)}: «{value}»: {Trail()}");
            }
            var d = ui.Draft; if (d is null) return;
            int at = Array.IndexOf(ids, d.Id);
            foreach (string name in at < 3 ? login : text) if (name != "VisiblePassword" || Box(name).Visibility == System.Windows.Visibility.Visible) Own(at, name, Box(name).Text);
            foreach (var (id, value) in Pending().Select(p => (p.Key, p.Value))) { int i = Array.IndexOf(ids, id); foreach (string part in value.Split('\u0001').Where((_, n) => i < 3 || n is 0 or 4)) Own(i, "the unsaved item", part); }
        }
        for (int step = 0; step < steps; step++)
        {
            switch (random.Next(20))
            {
                case < 6: current = random.Next(6); ui.Call("ShowItem", ids[current]); if (random.Next(2) == 0) ui.Settle(); Check("open " + M(current)); break;
                case < 12:
                {
                    string name = (current < 3 ? login : text)[random.Next(current < 3 ? 5 : 2)]; var box = Box(name);
                    if (name == "VisiblePassword" && box.Visibility != System.Windows.Visibility.Visible) ui.Click(ui.Control<Button>("ShowPassword"));
                    box.CaretIndex = box.Text.Length; box.SelectedText = random.Next(100).ToString(); Check("type " + name); break;
                }
                case 12: ui.Click(ui.Control<Button>("ShowPassword")); Check("show password"); break;
                case 13: Box("Search").Text = random.Next(2) == 0 ? "" : "<"; ui.Settle(); Check("search"); break;
                case 14: ui.Call("SetCompact", random.Next(2) == 0); ui.Settle(); Check("view"); break;
                case 15: if (random.Next(3) == 0 && Pending().Count > 0) { ui.Save(); Check("save"); } break;
                case 16: ui.Call("SetLanguage", random.Next(3)); Check("language"); break;
                case 17: if (random.Next(3) == 0 && Pending().ContainsKey(ids[current])) { ui.Call("RevertClick", ui.Window, new System.Windows.RoutedEventArgs()); Check("revert"); } break;
                default: break;
            }
            // Ctrl+Z and Ctrl+Y as the program gets them, in every field, after every step.
            foreach (string name in all)
            {
                if (random.Next(3) != 0) continue;
                var box = Box(name); var command = random.Next(4) == 0 ? ApplicationCommands.Redo : ApplicationCommands.Undo;
                var others = Pending(); string? open = ui.Draft?.Id; string[] texts = [.. all.Select(n => Box(n).Text)];
                if (command.CanExecute(null, box)) { command.Execute(null, box); undone++; }
                foreach (var (id, value) in others) if (id != open && Pending().GetValueOrDefault(id) != value) throw new Exception($"{command.Name} in {name} changed another item");
                for (int n = 0; n < all.Length; n++) if (all[n] != name && Box(all[n]).Text != texts[n]) throw new Exception($"{command.Name} in {name} changed {all[n]}");
                Check(command.Name + " " + name);
            }
        }
        ui.Close();
        Console.WriteLine($"PASS undo stress, seed {seed}: {steps} steps, {undone} times Ctrl+Z or Ctrl+Y changed a text");
    }
}
