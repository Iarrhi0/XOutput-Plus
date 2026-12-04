using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using XOutput.Tools;

namespace XOutput.UI.Windows
{
    /// <summary>
    /// XOutput+: list of game profiles (built in code, no XAML).
    /// </summary>
    public sealed class GameProfilesWindow : Window
    {
        private readonly Settings settings;
        private readonly GameProfileManager manager;
        private readonly Action save;
        private readonly ListBox list = new ListBox { Margin = new Thickness(0, 6, 0, 6), MinHeight = 160 };
        private readonly TextBlock status = new TextBlock { Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };

        public GameProfilesWindow(Settings settings, GameProfileManager manager, Action save)
        {
            this.settings = settings;
            this.manager = manager;
            this.save = save;
            Title = "Profils par jeu - XOutput+";
            Width = 480;
            Height = 460;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var root = new DockPanel { Margin = new Thickness(10) };
            var help = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "Quand un jeu de la liste est lancé, sa configuration est appliquée automatiquement. "
                    + "Quand il est fermé, le profil « Défaut » revient.\n"
                    + "Astuce : lance le jeu, corrige les touches (Modifier), puis clique « Enregistrer la configuration » : "
                    + "la correction est rangée dans le profil du jeu.",
            };
            DockPanel.SetDock(help, Dock.Top);
            DockPanel.SetDock(status, Dock.Top);
            root.Children.Add(help);
            root.Children.Add(status);

            var buttons = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            buttons.Children.Add(MakeButton("Ajouter un jeu (.exe)", AddGame));
            buttons.Children.Add(MakeButton("Enregistrer la config actuelle dans ce profil", SaveCurrent));
            buttons.Children.Add(MakeButton("Renommer", Rename));
            buttons.Children.Add(MakeButton("Supprimer", Delete));
            buttons.Children.Add(MakeButton("Fermer", () => Close()));
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(list);
            Content = root;

            manager.ActiveProfileChanged += Refresh;
            Closed += (s, e) => manager.ActiveProfileChanged -= Refresh;
            Refresh();
        }

        private static Button MakeButton(string text, Action action)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 4, 8, 4), Padding = new Thickness(8, 3, 8, 3) };
            button.Click += (s, e) => action();
            return button;
        }

        private void Refresh()
        {
            var selected = list.SelectedItem;
            list.Items.Clear();
            foreach (var profile in settings.GameProfiles)
            {
                list.Items.Add(profile);
            }
            if (selected != null && list.Items.Contains(selected))
            {
                list.SelectedItem = selected;
            }
            status.Text = "Profil actif : " + (manager.ActiveProfile?.Name ?? "Défaut") + "   •   " + settings.GameProfiles.Count + " jeu(x)";
        }

        private GameProfile Selected()
        {
            var profile = list.SelectedItem as GameProfile;
            if (profile == null)
            {
                MessageBox.Show(this, "Choisis d'abord un jeu dans la liste.", "XOutput+");
            }
            return profile;
        }

        private void AddGame()
        {
            var dialog = new OpenFileDialog { Filter = "Jeux (*.exe)|*.exe", Title = "Choisis le fichier .exe du jeu" };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            string exe = Path.GetFileName(dialog.FileName);
            if (settings.GameProfiles.Any(g => string.Equals(g.Exe, exe, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, exe + " a déjà un profil.", "XOutput+");
                return;
            }
            var profile = new GameProfile { Name = Path.GetFileNameWithoutExtension(exe), Exe = exe, Mapping = manager.CopyCurrent() };
            settings.GameProfiles.Add(profile);
            save();
            Refresh();
            list.SelectedItem = profile;
        }

        private void SaveCurrent()
        {
            var profile = Selected();
            if (profile == null)
            {
                return;
            }
            profile.Mapping = manager.CopyCurrent();
            save();
            MessageBox.Show(this, "Configuration actuelle enregistrée dans « " + profile.Name + " ».", "XOutput+");
        }

        private void Rename()
        {
            var profile = Selected();
            if (profile == null)
            {
                return;
            }
            var box = new TextBox { Text = profile.Name, Margin = new Thickness(10) };
            var ok = new Button { Content = "OK", IsDefault = true, Margin = new Thickness(10, 0, 10, 10), Width = 80, HorizontalAlignment = HorizontalAlignment.Right };
            var panel = new StackPanel();
            panel.Children.Add(box);
            panel.Children.Add(ok);
            var dialog = new Window { Title = "Renommer", Content = panel, Width = 320, SizeToContent = SizeToContent.Height, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            ok.Click += (s, e) => dialog.DialogResult = true;
            box.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(box.Text))
            {
                profile.Name = box.Text.Trim();
                save();
                Refresh();
            }
        }

        private void Delete()
        {
            var profile = Selected();
            if (profile == null)
            {
                return;
            }
            if (MessageBox.Show(this, "Supprimer le profil « " + profile.Name + " » ?", "XOutput+", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            {
                return;
            }
            settings.GameProfiles.Remove(profile);
            save();
            Refresh();
        }
    }
}
