using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;

namespace SuitoRide;

internal sealed class BluetoothDeviceWindow : SuitoDialog
{
    readonly ObservableCollection<BluetoothDeviceChoice> devices=[];
    readonly Dictionary<ulong,string> names=[];
    readonly ListBox list;
    readonly Button scan,connect,disconnect;
    readonly Button? pair;
    readonly TextBlock status=new() { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,0) };
    readonly DispatcherTimer scanTimer=new() { Interval=TimeSpan.FromSeconds(12) };
    BluetoothLEAdvertisementWatcher? watcher;
    readonly Guid? serviceFilter;
    readonly string? namePrefix;
    readonly Predicate<BluetoothDeviceChoice>? includeDevice;
    readonly string scanningMessage, emptyMessage, selectionMessage, scanErrorMessage, connectingMessage;
    bool connected, connecting, automaticConnection;
    public event Action<BluetoothDeviceChoice>? ConnectRequested;
    public event Action? DisconnectRequested;
    public event Action<BluetoothDeviceChoice>? PairRequested;
    public event Action? ManualScanRequested;
    public event Action? SearchStateChanged;
    public bool IsSearching => watcher!=null;

    public BluetoothDeviceWindow(string title,string scanLabel,string scanningMessage,string emptyMessage,
        string selectionMessage,string scanErrorMessage,string connectingMessage,Guid? serviceFilter=null,
        BluetoothDeviceChoice? selected=null,string? namePrefix=null,string? pairLabel=null,
        IReadOnlyList<(string Label, Action Action)>? extraActions=null, Predicate<BluetoothDeviceChoice>? includeDevice=null,
        TimeSpan? scanDuration=null)
    {
        Title=UiText.Get(title);
        this.serviceFilter=serviceFilter;
        this.namePrefix=namePrefix;
        this.includeDevice=includeDevice;
        if (scanDuration.HasValue) scanTimer.Interval=scanDuration.Value;
        this.scanningMessage=scanningMessage;
        this.emptyMessage=emptyMessage;
        this.selectionMessage=selectionMessage;
        this.scanErrorMessage=scanErrorMessage;
        this.connectingMessage=connectingMessage;
        Width=450;
        SizeToContent=SizeToContent.Height;
        ResizeMode=ResizeMode.NoResize;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new StackPanel { Margin=new Thickness(16) };
        list=new ListBox { Height=130, ItemsSource=devices, DisplayMemberPath=nameof(BluetoothDeviceChoice.Name) };
        list.SelectionChanged+=(_,_)=>RefreshButtons();
        panel.Children.Add(list);
        var actions=new WrapPanel { Margin=new Thickness(0,8,0,0) };
        scan=AddButton(ButtonIcons.Search,scanLabel,()=>{
            ManualScanRequested?.Invoke();
            if(automaticConnection)
            {
                connecting=false;
                automaticConnection=false;
                RefreshButtons();
            }
            StartScan();
        });
        connect=AddButton(ButtonIcons.Connect,"Připojit vybraný",()=>{
            if(list.SelectedItem is not BluetoothDeviceChoice selected)return;
            StopScan();
            connecting=true;
            automaticConnection=false;
            status.Text=UiText.Get(this.connectingMessage);
            RefreshButtons();
            ConnectRequested?.Invoke(selected);
        });
        disconnect=AddButton(ButtonIcons.Disconnect,"Odpojit",()=>DisconnectRequested?.Invoke());
        if (pairLabel != null)
        {
            pair = new ActionButton(ButtonIcons.Connect, pairLabel, prompt: true)
                { Margin = new Thickness(0,0,6,4), Padding = new Thickness(9,5,9,5) };
            pair.Click += (_, _) =>
            {
                if (list.SelectedItem is not BluetoothDeviceChoice choice) return;
                StopScan();
                PairRequested?.Invoke(choice);
            };
            actions.Children.Add(pair);
        }
        if (extraActions != null)
            foreach (var (label, action) in extraActions)
                AddButton(ButtonIcons.Battery, label, () => { StopScan(); action(); }, prompt: true);
        panel.Children.Add(actions);
        panel.Children.Add(status);
        Content=panel;
        scanTimer.Tick+=(_,_)=>{
            StopScan();
            status.Text=UiText.Get(devices.Count==0 ? this.emptyMessage : this.selectionMessage);
        };
        if(selected!=null)
        {
            devices.Add(selected);
            list.SelectedItem=selected;
        }
        Loaded+=(_,_)=>{if(!connected&&!connecting&&selected==null)StartScan();};
        Closed+=(_,_)=>StopScan();

        Button AddButton(System.Windows.Media.Geometry icon,string label,Action action,bool prompt=false)
        {
            var button=new ActionButton(icon, label, prompt) { Margin=new Thickness(0,0,6,4), Padding=new Thickness(9,5,9,5) };
            button.Click+=(_,_)=>action();
            actions.Children.Add(button);
            return button;
        }
    }

    public void UpdateConnection(bool isConnected,string? message,bool isConnecting=false,bool isAutomatic=false)
    {
        connected=isConnected;
        connecting=isConnecting;
        automaticConnection=isAutomatic;
        status.Text=message??"";
        RefreshButtons();
    }

    public void ConnectionLost(string message)
    {
        connected=false;
        if(!connecting)status.Text=message;
        RefreshButtons();
    }

    void RefreshButtons()
    {
        scan.IsEnabled=!connecting||automaticConnection;
        connect.IsEnabled=scan.IsEnabled&&list.SelectedItem is BluetoothDeviceChoice;
        disconnect.IsEnabled=connecting||connected;
        if (pair != null) pair.IsEnabled = !connecting && list.SelectedItem is BluetoothDeviceChoice;
    }

    void StartScan()
    {
        StopScan();
        devices.Clear();
        names.Clear();
        var search=new BluetoothLEAdvertisementWatcher { ScanningMode=BluetoothLEScanningMode.Active };
        watcher=search;
        search.Received+=AdvertisementReceived;
        search.Stopped+=ScanStopped;
        try
        {
            search.Start();
            status.Text=UiText.Get(scanningMessage);
            scanTimer.Start();
            SearchStateChanged?.Invoke();
        }
        catch(Exception ex)
        {
            StopScan();
            status.Text=UiText.Get(scanErrorMessage)+" "+ex.Message;
        }
    }

    void StopScan()
    {
        scanTimer.Stop();
        if(watcher is not { } search)return;
        watcher=null;
        search.Received-=AdvertisementReceived;
        search.Stopped-=ScanStopped;
        if(search.Status==BluetoothLEAdvertisementWatcherStatus.Started)search.Stop();
        SearchStateChanged?.Invoke();
    }

    void ScanStopped(BluetoothLEAdvertisementWatcher sender,BluetoothLEAdvertisementWatcherStoppedEventArgs args)
    {
        if(args.Error==BluetoothError.Success)return;
        var error=args.Error;
        Dispatcher.BeginInvoke(()=>{
            if(!ReferenceEquals(sender,watcher))return;
            StopScan();
            status.Text=UiText.Get(scanErrorMessage)+" "+error;
        });
    }

    void AdvertisementReceived(BluetoothLEAdvertisementWatcher sender,BluetoothLEAdvertisementReceivedEventArgs args)
    {
        var name=args.Advertisement.LocalName;
        bool advertisesSram = namePrefix == "SRAM " &&
            (args.Advertisement.ManufacturerData.Any(data => data.CompanyId == 0x0933) ||
                args.Advertisement.GetSectionsByType(0x16).Any(section =>
                {
                    if (section.Data.Length < 2) return false;
                    using var reader = Windows.Storage.Streams.DataReader.FromBuffer(section.Data);
                    return reader.ReadByte() == 0x51 && reader.ReadByte() == 0xFE;
                }));
        if (namePrefix != null && !advertisesSram && !name.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase)) return;
        bool advertisesService=serviceFilter is Guid service&&args.Advertisement.ServiceUuids.Contains(service);
        if(!advertisesService&&!advertisesSram&&string.IsNullOrWhiteSpace(name))return;
        ulong address=args.BluetoothAddress;
        var type=args.BluetoothAddressType;
        Dispatcher.BeginInvoke(()=>{
            if(!ReferenceEquals(sender,watcher))return;
            if(!string.IsNullOrWhiteSpace(name))names[address]=name;
            var existing=devices.FirstOrDefault(item=>item.Address==address);
            if(existing==null&&serviceFilter!=null&&!advertisesService)return;
            var item=new BluetoothDeviceChoice(address,names.GetValueOrDefault(address)??$"{(advertisesSram ? "SRAM" : Title)} · {address:X12}",type);
            if (includeDevice?.Invoke(item) == false)
            {
                if (existing != null) devices.Remove(existing);
                return;
            }
            if(existing==null)devices.Add(item);
            else if(existing!=item)
            {
                bool selected=Equals(list.SelectedItem,existing);
                devices[devices.IndexOf(existing)]=item;
                if(selected)list.SelectedItem=item;
            }
        });
    }
}
