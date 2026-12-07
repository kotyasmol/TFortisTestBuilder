using CommunityToolkit.Mvvm.ComponentModel;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Steps;
using TestBuilder.Services;
using TestBuilder.Services.Logging;
using TestBuilder.ViewModels.NodifyVM;
namespace TestBuilder.ViewModels.StepVM;
public partial class SerialConsoleNodeViewModel : NodeViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTimeout))]
    private bool connectOnly;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeIndex), nameof(ShowsCommand), nameof(ShowsResponse), nameof(ShowsQuietTime), nameof(ShowsTimeout), nameof(MarkerLabel))]
    private SerialConsoleMode mode;
    public int ModeIndex { get => (int)Mode; set { if (value is >= 0 and <= 2) Mode = (SerialConsoleMode)value; } }
    public bool ShowsCommand => Mode != SerialConsoleMode.WaitForText;
    public bool ShowsResponse => Mode != SerialConsoleMode.SendOnly;
    public bool ShowsQuietTime => Mode == SerialConsoleMode.Exchange;
    public bool ShowsTimeout => ConnectOnly || Mode != SerialConsoleMode.SendOnly;
    public string MarkerLabel => Mode == SerialConsoleMode.WaitForText ? "Ожидаемая строка" : "Маркер конца (пусто — тишина)";
    [ObservableProperty] private string deviceId = "";
    public bool UsesLegacyConnection => string.IsNullOrEmpty(DeviceId);
    partial void OnDeviceIdChanged(string value) => OnPropertyChanged(nameof(UsesLegacyConnection));
    [ObservableProperty] private string portName = "";
    [ObservableProperty] private int baudRate = 115200;
    [ObservableProperty] private string command = "";
    [ObservableProperty] private string responseTerminator = "";
    [ObservableProperty] private int quietMs = 500;
    [ObservableProperty] private int timeoutMs = 10000;
    [ObservableProperty] private string outputVariableName = "Console.Response";
    public ConnectorViewModel In { get; }
    public ConnectorViewModel TrueOut { get; }
    public ConnectorViewModel FalseOut { get; }
    public SerialConsoleNodeViewModel()
    {
        Title = "Serial Console";
        In = new ConnectorViewModel { Title = "In" }; TrueOut = new ConnectorViewModel { Title = "True" }; FalseOut = new ConnectorViewModel { Title = "False" };
        AddInput(In); AddOutput(TrueOut); AddOutput(FalseOut);
    }
    public SerialConsoleOptions Options => new() { ConnectOnly = ConnectOnly, Mode = Mode, DeviceId = DeviceId, PortName = PortName, BaudRate = BaudRate, Command = Command, ResponseTerminator = ResponseTerminator, QuietMs = QuietMs, TimeoutMs = TimeoutMs, OutputVariableName = OutputVariableName };
    public ITestStep CreateStep(ISerialConsoleSession console, ILogger logger, TestBuilder.Domain.Modbus.ConsoleDeviceDefinition? device = null) => new SerialConsoleStep(Options, console, logger, device);
    public static SerialConsoleNodeViewModel FromOptions(SerialConsoleOptions o) => new() { ConnectOnly = o.ConnectOnly, Mode = o.Mode, DeviceId = o.DeviceId, PortName = o.PortName, BaudRate = o.BaudRate, Command = o.Command, ResponseTerminator = o.ResponseTerminator, QuietMs = o.QuietMs, TimeoutMs = o.TimeoutMs, OutputVariableName = o.OutputVariableName };
    public override NodeViewModel Clone() => FromOptions(Options);
}
