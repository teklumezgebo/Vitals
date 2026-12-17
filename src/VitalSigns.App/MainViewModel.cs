using System.Collections.ObjectModel;
using System.IO;
using System.IO.Ports;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VitalSigns.Core.Protocol;

namespace VitalSigns.App;

public partial class MainViewModel : ObservableObject
{
    private static readonly TimeSpan NoDataTimeout = TimeSpan.FromSeconds(3); // P-84

    private readonly FrameParser _parser = new();
    private readonly DispatcherTimer _staleCheck = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private SerialPort? _port;
    private DateTime _lastVitalsUtc;

    public ObservableCollection<string> Ports { get; } = new();

    [ObservableProperty] private string? _selectedPort;
    [ObservableProperty] private string _connectLabel = "Connect";
    [ObservableProperty] private string _spO2Text = "--";
    [ObservableProperty] private string _statusText = "Not connected";
    [ObservableProperty] private Brush _statusBrush = Brushes.Gray;

    public MainViewModel()
    {
        RefreshPorts();
        // Never leave an old SpO2 on screen when the device stops talking
        _staleCheck.Tick += (_, _) =>
        {
            if (_port != null && DateTime.UtcNow - _lastVitalsUtc > NoDataTimeout)
                Show("--", "No data from device", Brushes.Gray);
        };
    }

    [RelayCommand]
    private void RefreshPorts()
    {
        Ports.Clear();
        foreach (var name in SerialPort.GetPortNames().Order()) Ports.Add(name);
        SelectedPort ??= Ports.FirstOrDefault();
    }

    [RelayCommand]
    private void Connect()
    {
        if (_port != null) { Disconnect(); return; }
        if (SelectedPort is null) { StatusText = "Select a COM port"; return; }

        var port = new SerialPort(SelectedPort, 115200); // 8N1 by default
        try
        {
            port.Open();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            port.Dispose();
            Show("--", $"Cannot open {SelectedPort}: {ex.Message}", Brushes.IndianRed);
            return;
        }

        port.DataReceived += OnDataReceived;
        _port = port;
        _parser.Reset(); // P-82
        _lastVitalsUtc = DateTime.UtcNow;
        _staleCheck.Start();
        ConnectLabel = "Disconnect";
        Show("--", "Waiting for data…", Brushes.Gray);
    }

    public void Disconnect()
    {
        _staleCheck.Stop();
        try { _port?.Close(); } catch (IOException) { } // unplugged ports can throw on close
        _port = null;
        ConnectLabel = "Connect";
        Show("--", "Not connected", Brushes.Gray);
    }

    // Serial thread: copy the bytes, then parse on the UI thread so the parser has one owner
    private void OnDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        var port = (SerialPort)sender;
        byte[] buf;
        try
        {
            buf = new byte[port.BytesToRead];
            buf = buf[..port.Read(buf, 0, buf.Length)];
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return; // port closed or unplugged; the stale check shows "No data"
        }

        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            if (port != _port) return; // data from a port we already closed
            foreach (var frame in _parser.Feed(buf))
                if (frame.Type == Vitals.Type) ShowVitals(Vitals.Decode(frame.Payload));
        });
    }

    private void ShowVitals(Vitals v)
    {
        _lastVitalsUtc = DateTime.UtcNow;
        if (v.SensorOff) Show("--", "No finger on sensor", Brushes.Orange);
        else if (v.SpO2 is int spo2) Show(spo2.ToString(), "Finger on sensor", Brushes.LightGreen);
        else Show("--", "Finger on sensor, measuring…", Brushes.LightGreen);
    }

    private void Show(string spo2, string status, Brush brush)
    {
        SpO2Text = spo2;
        StatusText = status;
        StatusBrush = brush;
    }
}
