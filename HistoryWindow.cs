using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace SuitoRide;

internal sealed class HistoryWindow : SuitoDialog
{
    readonly RideHistoryStore store;
    readonly StravaService strava;
    readonly CheckBox autoUpload;
    readonly DataGrid grid;
    readonly Dictionary<Guid, HistoryRow> rows = new();
    readonly TextBlock summary,status;
    readonly Button send,connect,forget,export,routePhotos,linkActivity;
    public HistoryWindow(RideHistoryStore store, StravaService strava)
    {
        this.store=store;
        this.strava=strava;
        Title=UiText.Get("Historie tréninků");Width=1170;Height=550;MinWidth=650;MinHeight=350;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new DockPanel{Margin=new Thickness(16)};
        summary=new TextBlock{Margin=new Thickness(0,0,0,8),TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(summary,Dock.Top);panel.Children.Add(summary);
        var actions=new WrapPanel{Margin=new Thickness(0,0,0,8)};
        connect=new ActionButton(ButtonIcons.Connect, "Propojit Stravu", prompt: true){ Padding=new Thickness(9,5,9,5),Margin=new Thickness(0,0,8,5)};
        send=new ActionButton(ButtonIcons.Upload, "Odeslat vybranou jízdu na Stravu", prompt: true){ Padding=new Thickness(9,5,9,5),Margin=new Thickness(0,0,8,5)};
        export=new ActionButton(ButtonIcons.Save, "Uložit trénink", prompt: true){ Padding=new Thickness(9,5,9,5),Margin=new Thickness(0,0,8,5)};
        routePhotos=new ActionButton(ButtonIcons.Panorama, "Fotky z trasy", prompt: true){ Padding=new Thickness(9,5,9,5),Margin=new Thickness(0,0,8,5)};
        forget=new ActionButton(ButtonIcons.Disconnect, "Odebrat uložené spojení", prompt: true){ Padding=new Thickness(9,5,9,5),Margin=new Thickness(0,0,8,5)};
        linkActivity = new ActionButton(ButtonIcons.External, "Přiřadit aktivitu na Stravě", prompt: true)
        { Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 8, 5) };
        actions.Children.Add(connect);actions.Children.Add(send);actions.Children.Add(linkActivity);actions.Children.Add(export);actions.Children.Add(routePhotos);actions.Children.Add(forget);
        DockPanel.SetDock(actions,Dock.Top);panel.Children.Add(actions);
        status=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
        autoUpload = new CheckBox
        {
            Content = UiText.Get("Po dokončení automaticky odeslat na Stravu"),
            Foreground = Foreground, Margin = new Thickness(0, 0, 0, 8)
        };
        autoUpload.Click += (_, _) =>
        {
            try { strava.SetAutoUpload(autoUpload.IsChecked == true); RefreshStatus(); }
            catch (Exception ex)
            {
                autoUpload.IsChecked = strava.AutoUploadEnabled;
                status.Text = UiText.Get("Volbu automatického odesílání se nepodařilo uložit.") + " " + ex.Message;
            }
        };
        DockPanel.SetDock(autoUpload, Dock.Top);panel.Children.Add(autoUpload);
        DockPanel.SetDock(status,Dock.Top);panel.Children.Add(status);
        grid=new DataGrid{AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,
            HeadersVisibility=DataGridHeadersVisibility.Column,SelectionUnit=DataGridSelectionUnit.FullRow,SelectionMode=DataGridSelectionMode.Single};
        void Column(string name,string field,double width)=>grid.Columns.Add(new DataGridTextColumn
            {Header=name,Binding=new Binding($"Ride.{field}"),Width=width});
        Column(UiText.Get("Datum"),"DateDisplay",135);Column(UiText.Get("Trasa"),"RouteName",180);Column(UiText.Get("Stav"),"ResultDisplay",110);
        AddStravaColumn();
        Column(UiText.Get("Čas"),"DurationDisplay",90);Column(UiText.Get("Vzdálenost"),"DistanceDisplay",105);
        Column(UiText.Get("Prům. rychlost"),"AverageSpeedDisplay",120);Column(UiText.Get("Prům. výkon"),"PowerDisplay",100);
        try{
            var (rides, invalid) = store.Load();
            foreach (var ride in rides) rows[ride.Id] = new HistoryRow(ride);
            grid.ItemsSource = rows.Values.ToArray();
            summary.Text=rides.Count==0?UiText.Get("Zatím nemáš uložené žádné jízdy."):UiText.Format($"Uložené jízdy: {rides.Count} · celkem {rides.Sum(r=>r.DistanceMeters)/1000:F1} km");
            if(invalid>0)summary.Text+=UiText.Format($" Některé záznamy ({invalid}) se nepodařilo načíst.");
        }catch(Exception ex){summary.Text=UiText.Get("Historii se nepodařilo načíst: ")+ex.Message;}
        panel.Children.Add(grid);Content=panel;
        connect.Click+=(_,_)=>{new StravaConnectWindow(strava){Owner=this}.ShowDialog();RefreshStatus();};
        forget.Click+=async (_,_)=>{
            if(MessageBox.Show(this,UiText.Get("Odebrat uložené propojení se Stravou z tohoto počítače?"),"Strava",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            SetActionsEnabled(false);
            try{await strava.ForgetAsync();RefreshStatus();}catch(Exception ex){status.Text=UiText.Get("Spojení nelze odebrat: ")+ex.Message;}
            finally { SetActionsEnabled(true); }
        };
        linkActivity.Click += LinkActivity;
        send.Click+=SendRide;export.Click+=ExportRide;routePhotos.Click+=OpenRoutePhotos;
        RefreshStatus();
        strava.UploadStatusChanged += OnUploadStatusChanged;
        Closed += (_, _) => strava.UploadStatusChanged -= OnUploadStatusChanged;
    }

    void AddStravaColumn()
    {
        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 2, 4, 2));
        stack.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new Binding("Strava.Label"));
        label.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Strava.Tooltip"));
        stack.AppendChild(label);

        var action = new FrameworkElementFactory(typeof(ActionButton));
        action.SetBinding(ContentControl.ContentProperty, new Binding("Strava.Action"));
        action.SetBinding(ActionButton.IconProperty, new Binding("Strava.Icon"));
        action.SetBinding(UIElement.VisibilityProperty, new Binding("Strava.ActionVisibility"));
        action.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        action.SetValue(Control.PaddingProperty, new Thickness(5, 2, 5, 2));
        action.AddHandler(Button.ClickEvent, new RoutedEventHandler(StravaRowAction));
        stack.AppendChild(action);
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Strava", Width = DataGridLength.SizeToCells, MinWidth = 155,
            CellTemplate = new DataTemplate { VisualTree = stack }
        });
    }

    void OnUploadStatusChanged(Guid rideId)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (IsLoaded && rows.TryGetValue(rideId, out var row))
                row.UpdateStrava(strava.GetUploadStatus(strava.TryReadAthlete(), rideId));
        });
    }

    async void StravaRowAction(object sender, RoutedEventArgs e)
    {
        if (sender is not ActionButton { DataContext: HistoryRow row }) return;
        if (row.Strava.ActivityId is long activity)
        {
            string url = "https://www.strava.com/activities/" + activity.ToString(CultureInfo.InvariantCulture);
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            { status.Text = UiText.Get("Aktivitu na Stravě se nepodařilo otevřít."); }
            return;
        }

        if (!send.IsEnabled) return;
        grid.SelectedItem = row;
        await SendRideAsync(row.Ride);
    }

    void RefreshStatus()
    {
        autoUpload.IsEnabled = strava.IsConnected;
        autoUpload.IsChecked = strava.AutoUploadEnabled;
        status.Text = UiText.Get(strava.IsConnected ? "Strava připojena." : "Strava nepřipojena.");
        long? athlete = strava.TryReadAthlete();
        foreach (var row in rows.Values) row.UpdateStrava(strava.GetUploadStatus(athlete, row.Ride.Id));
    }

    void SetActionsEnabled(bool enabled)
    {
        send.IsEnabled=connect.IsEnabled=forget.IsEnabled=export.IsEnabled=routePhotos.IsEnabled=linkActivity.IsEnabled=enabled;
        autoUpload.IsEnabled = enabled && strava.IsConnected;
    }
    void ExportRide(object s,RoutedEventArgs e)
    {
        if(grid.SelectedItem is not HistoryRow { Ride: var ride }){status.Text=UiText.Get("Nejprve vyber jízdu.");return;}
        var dialog = new SaveFileDialog
        {
            Filter = UiText.Get("Trénink FIT (*.fit)|*.fit") + "|" + UiText.Get("Trénink TCX (*.tcx)|*.tcx"),
            AddExtension = true,
            FileName = $"SuitoRide-{ride.StartedAt:yyyy-MM-dd-HHmm}"
        };
        if (dialog.ShowDialog(this) != true) return;

        string extension = Path.GetExtension(dialog.FileName);
        bool fit = extension.Equals(".fit", StringComparison.OrdinalIgnoreCase);
        if (!fit && !extension.Equals(".tcx", StringComparison.OrdinalIgnoreCase))
        {
            status.Text = UiText.Get("Zvol příponu .fit nebo .tcx.");
            return;
        }
        try
        {
            File.WriteAllBytes(dialog.FileName, fit ? FitExporter.Create(ride) : TcxExporter.Create(ride));
            status.Text = UiText.Get(fit ? "Soubor FIT byl uložen." : "Soubor TCX byl uložen.");
            if (fit && store.FindSnapshot(ride) is { } snapshot)
            {
                try { RideArchive.SaveSnapshot(dialog.FileName, File.ReadAllBytes(snapshot), overwrite: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    status.Text += " " + UiText.Get("Snímek z jízdy se nepodařilo uložit.");
                }
            }
            if (fit)
            {
                try { RideArchive.SaveMapillaryPhotos(dialog.FileName, store.PhotoFolder(ride.Id), overwrite: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    status.Text += " " + UiText.Get("Fotky z trasy se nepodařilo uložit.");
                }
            }
        }
        catch (Exception ex)
        {
            status.Text = UiText.Get(fit ? "FIT nelze uložit: " : "TCX nelze uložit: ") + ex.Message;
        }
    }
    void OpenRoutePhotos(object sender, RoutedEventArgs e)
    {
        if (grid.SelectedItem is not HistoryRow { Ride: var ride })
        {
            status.Text = UiText.Get("Nejprve vyber jízdu.");
            return;
        }
        var folder = store.PhotoFolder(ride.Id);
        try
        {
            if (!Directory.Exists(folder) ||
                (!Directory.EnumerateFiles(folder, "*.png").Any() && !Directory.EnumerateFiles(folder, "*.jpg").Any()))
            {
                status.Text = UiText.Get("Tato jízda nemá uložené fotky z trasy.");
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            status.Text = UiText.Get("Složku s fotkami se nepodařilo otevřít.");
        }
    }

    async void LinkActivity(object sender, RoutedEventArgs e)
    {
        if (grid.SelectedItem is not HistoryRow row)
        {
            status.Text = UiText.Get("Nejprve vyber jízdu.");
            return;
        }

        try
        {
            var dialog = new StravaActivityLinkWindow(row.Ride, strava.GetActivityLink(row.Ride.Id)) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            SetActionsEnabled(false);
            await strava.SetActivityLinkAsync(row.Ride.Id, dialog.ActivityId);
            status.Text = UiText.Get(dialog.ActivityId != null ? "Odkaz na aktivitu je uložený." : "Odkaz na aktivitu byl odebrán.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status.Text = UiText.Get("Odkaz na aktivitu se nepodařilo uložit.") + " " + ex.Message;
        }
        finally { SetActionsEnabled(true); }
    }

    async void SendRide(object s,RoutedEventArgs e)
    {
        if (grid.SelectedItem is not HistoryRow row) { status.Text = UiText.Get("Nejprve vyber jízdu."); return; }
        if (row.Strava.ActivityId is not null) { status.Text = UiText.Get("Odkaz na aktivitu je uložený."); return; }
        await SendRideAsync(row.Ride);
    }

    async Task SendRideAsync(RideRecord ride)
    {
        if(!strava.IsConnected){status.Text=UiText.Get("Nejprve propoj účet Strava.");return;}
        var details = new RideUploadWindow(UiText.Get("Odeslat vybranou jízdu na Stravu"), ride) { Owner = this };
        if (details.ShowDialog() != true) return;
        SetActionsEnabled(false);
        status.Text=UiText.Get("Odesílám jízdu a čekám na zpracování ve Stravě…");
        try{
            long id=await strava.SendAsync(ride, details.ActivityName, details.Description, CancellationToken.None);
            status.Text=UiText.Format($"Jízda je na Stravě uložená (aktivita {id}).");
        }catch(Exception ex){status.Text=UiText.Get("Jízdu nelze odeslat: ")+ex.Message;}
        finally{SetActionsEnabled(true);}
    }

    sealed class HistoryRow(RideRecord ride) : INotifyPropertyChanged
    {
        public RideRecord Ride { get; } = ride;
        public StravaCell Strava { get; private set; } = new("");
        public event PropertyChangedEventHandler? PropertyChanged;

        public void UpdateStrava(StravaUploadStatus status)
        {
            var next = status.State switch
            {
                StravaUploadState.Linked => new StravaCell("Ručně přiřazeno", "Otevřít na Stravě", ButtonIcons.External, ActivityId: status.ActivityId),
                StravaUploadState.Sent => new StravaCell("Odesláno", "Otevřít na Stravě", ButtonIcons.External, ActivityId: status.ActivityId),
                StravaUploadState.Failed => new StravaCell("Odeslání selhalo", "Zkusit znovu", ButtonIcons.Refresh, Prompt: true),
                StravaUploadState.Pending => new StravaCell("Čeká na zpracování", "Ověřit stav", ButtonIcons.Search, Prompt: true),
                StravaUploadState.Sending => new StravaCell("Odesílá se"),
                StravaUploadState.Unknown => new StravaCell("Výsledek neznámý",
                    Hint: "Výsledek předchozího odeslání není známý. Nejdřív ověř aktivitu ve Stravě, aby nevznikla duplicita."),
                StravaUploadState.Disconnected => new StravaCell("Strava nepřipojena."),
                _ => new StravaCell("Neodesláno")
            };
            if (next == Strava) return;
            Strava = next;
            PropertyChanged?.Invoke(this, new(nameof(Strava)));
        }
    }

    sealed record StravaCell(string State, string? ActionKey = null, Geometry? Icon = null, bool Prompt = false,
        long? ActivityId = null, string? Hint = null)
    {
        public string Label => UiText.Get(State);
        public string? Action => ActionKey == null ? null : UiText.ActionLabel(ActionKey, Prompt);
        public Visibility ActionVisibility => ActionKey == null ? Visibility.Collapsed : Visibility.Visible;
        public string? Tooltip => Hint == null ? null : UiText.Get(Hint);
    }
}
