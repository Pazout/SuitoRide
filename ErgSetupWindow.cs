using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace SuitoRide;

internal sealed class ErgSetupWindow : SuitoDialog
{
    readonly ComboBox workouts = new() { MinWidth = 250, Margin = new Thickness(0, 0, 18, 0) };
    readonly TextBox ftp = new() { Width = 70 };
    readonly DataGrid blocks = new()
    {
        AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
        SelectionMode = DataGridSelectionMode.Single, CanUserSortColumns = false,
        Margin = new Thickness(0, 12, 0, 8)
    };
    readonly ObservableCollection<Row> custom;
    readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) };
    readonly ActionButton add = new(ButtonIcons.Add, "Přidat interval");
    readonly ActionButton remove = new(ButtonIcons.Trash, "Odebrat interval");

    public (ErgWorkout Workout, int Ftp)? Selection { get; private set; }
    public bool RampTestRequested { get; private set; }

    public ErgSetupWindow(ErgPreferences preferences, RideHistoryStore historyStore)
    {
        Title = UiText.Get("Intervalový trénink ERG");
        Width = 670;
        Height = 530;
        MinHeight = 370;
        MinWidth = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        custom = new(preferences.CustomIntervals.Select(block => new Row(block)));
        ftp.Text = preferences.Ftp.ToString();
        System.Windows.Automation.AutomationProperties.SetName(ftp, "FTP");
        System.Windows.Automation.AutomationProperties.SetName(workouts, UiText.Get("Trénink"));

        var layout = new DockPanel { Margin = new Thickness(18) };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(workouts);
        header.Children.Add(new Label { Content = "FTP (W)", Foreground = Foreground, Target = ftp });
        header.Children.Add(ftp);
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);

        var footer = new StackPanel();
        var editActions = new WrapPanel();
        footer.Children.Add(editActions);
        AddButton(editActions, add, (_, _) =>
        {
            if (custom.Count >= ErgWorkout.MaximumBlocks) return;
            var row = new Row(new(180, 60, true));
            custom.Add(row);
            blocks.SelectedItem = row;
            blocks.ScrollIntoView(row);
        });
        AddButton(editActions, remove, (_, _) =>
        {
            if (custom.Count > 1 && blocks.SelectedItem is Row row) custom.Remove(row);
        });
        footer.Children.Add(message);
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        footer.Children.Add(actions);
        AddButton(actions, new ActionButton(ButtonIcons.Save, "Uložit nastavení"), (_, _) => Save());
        AddButton(actions, new ActionButton(ButtonIcons.Play, "Spustit trénink"), (_, _) => Start());
        AddButton(actions, new ActionButton(ButtonIcons.Fit, "Test FTP", prompt: true), (_, _) => StartRampTest());
        AddButton(actions, new ActionButton(ButtonIcons.History, "Historie FTP", prompt: true),
            (_, _) => new FtpHistoryWindow(historyStore) { Owner = this }.ShowDialog());
        AddButton(actions, new ActionButton(ButtonIcons.Close, "Zavřít") { IsCancel = true }, (_, _) => Close());
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);

        blocks.Columns.Add(Column("Délka (min:s)", nameof(Row.Duration)));
        blocks.Columns.Add(Column("Cíl (% FTP nebo W)", nameof(Row.Target)));
        layout.Children.Add(blocks);
        Content = layout;

        workouts.ItemsSource = ErgWorkout.Presets.Select(workout => UiText.Get(workout.Name))
            .Append(UiText.Get("Vlastní trénink")).ToArray();
        workouts.SelectionChanged += (_, _) => SelectWorkout();
        workouts.SelectedIndex = 0;
    }

    void SelectWorkout()
    {
        if (workouts.SelectedIndex < 0) return;
        bool editable = workouts.SelectedIndex == ErgWorkout.Presets.Count;
        blocks.IsReadOnly = !editable;
        blocks.ItemsSource = editable ? custom : ErgWorkout.Presets[workouts.SelectedIndex].Intervals.Select(block => new Row(block)).ToArray();
        add.Visibility = remove.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        message.Text = editable
            ? UiText.Get("Zadej délku jako 3:30 a cíl jako 90 % nebo 180 W.")
            : UiText.Format($"Délka tréninku: {ErgWorkout.Presets[workouts.SelectedIndex].TotalSeconds / 60} min");
    }

    ErgPreferences? Save()
    {
        blocks.CommitEdit(DataGridEditingUnit.Cell, true);
        blocks.CommitEdit(DataGridEditingUnit.Row, true);
        if (!int.TryParse(ftp.Text, out int watts) || watts is < 1 or > 1000)
        {
            message.Text = UiText.Get("Zadej FTP od 1 do 1000 W.");
            ftp.Focus();
            return null;
        }
        var parsed = new ErgInterval[custom.Count];
        for (int i = 0; i < custom.Count; i++)
        {
            if (ErgInterval.TryParse(custom[i].Duration, custom[i].Target, out parsed[i])) continue;
            message.Text = UiText.Format($"Vlastní trénink: zkontroluj délku a cíl v intervalu {i + 1}.");
            return null;
        }
        if (parsed.Sum(block => block.Seconds) > ErgWorkout.MaximumDurationSeconds)
        {
            message.Text = UiText.Get("Vlastní trénink může trvat nejvýše 8 hodin.");
            return null;
        }
        var result = new ErgPreferences(watts, parsed);
        try { result.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message.Text = UiText.Get("Nastavení ERG se nepodařilo uložit.");
            return null;
        }
        message.Text = UiText.Get("Nastavení uloženo.");
        return result;
    }

    void Start()
    {
        if (Save() is not { } settings) return;
        var workout = workouts.SelectedIndex < ErgWorkout.Presets.Count
            ? ErgWorkout.Presets[workouts.SelectedIndex] : new ErgWorkout("Vlastní trénink", settings.CustomIntervals);
        Selection = (workout, settings.Ftp);
        DialogResult = true;
    }

    void StartRampTest()
    {
        string explanation = UiText.Get("Po pětiminutovém rozjetí začne test kolem 80 W a každou minutu přidá 20 W. Až výkon neudržíš, přestaň šlapat. Test se ukončí automaticky. Výsledek si můžeš potvrdit nebo ponechat dosavadní FTP. Spustit test?");
        if (MessageBox.Show(this, explanation, UiText.Get("Test FTP"), MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        RampTestRequested = true;
        DialogResult = true;
    }

    void AddButton(Panel panel, ActionButton button, RoutedEventHandler action)
    {
        button.SetResourceReference(StyleProperty, "HighContrastButton");
        button.Margin = new Thickness(4);
        button.Click += action;
        panel.Children.Add(button);
    }

    static DataGridTextColumn Column(string label, string field) => new()
    {
        Header = UiText.Get(label), Width = new DataGridLength(1, DataGridLengthUnitType.Star),
        Binding = new Binding(field) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }
    };

    public sealed class Row(ErgInterval block)
    {
        public string Duration { get; set; } = block.DurationText;
        public string Target { get; set; } = block.TargetText;
    }
}
