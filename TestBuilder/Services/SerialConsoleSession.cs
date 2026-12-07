using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.IO.Ports;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TestBuilder.Domain.Modbus;

namespace TestBuilder.Services;
public interface ISerialConsoleSession
{
    Task ConnectAsync(ConsoleDeviceDefinition device, int timeoutMs, CancellationToken token)
        => throw new NotSupportedException("Этот транспорт не поддерживает ожидание подключения консоли.");
    Task SendAsync(ConsoleDeviceDefinition device, string command, CancellationToken token)
        => throw new NotSupportedException("Этот транспорт не поддерживает отправку без ожидания ответа.");
    Task<string> WaitForTextAsync(ConsoleDeviceDefinition device, string marker, int timeoutMs, CancellationToken token)
        => throw new NotSupportedException("Этот транспорт не поддерживает ожидание строки консоли.");
    Task<string> ExchangeAsync(string port, int baudRate, string command, string terminator, int quietMs, int timeoutMs, CancellationToken token);
    Task<string> ExchangeAsync(ConsoleDeviceDefinition device, string command, string terminator, int quietMs, int timeoutMs, CancellationToken token)
    {
        // Old injected transports may only support the original 8N1 protocol. Never silently drop new settings.
        if (device.Parity != Parity.None || device.DataBits != 8 || device.StopBits != StopBits.One ||
            device.EncodingName != "utf-8" || device.LineEnding != "\n" || device.DtrEnable || device.RtsEnable)
            throw new NotSupportedException("Этот транспорт не поддерживает заданные параметры консоли.");
        return ExchangeAsync(device.PortName, device.BaudRate, command, terminator, quietMs, timeoutMs, token);
    }
}
public sealed class SerialConsoleSession : ISerialConsoleSession, IDisposable
{
    private IConsolePort? _port;
    private readonly Func<ConsoleDeviceDefinition, IConsolePort> _createPort;
    private ConsoleDeviceDefinition? _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ISerialPortCatalog _catalog;
    private readonly Func<string, IEnumerable<string>> _excludedPorts;
    private readonly Dictionary<string, string> _resolvedPorts = new(StringComparer.Ordinal);
    public SerialConsoleSession() : this(new SystemSerialPortCatalog(), _ => Array.Empty<string>()) { }
    internal SerialConsoleSession(ISerialPortCatalog catalog, Func<string, IEnumerable<string>> excludedPorts,
        Func<ConsoleDeviceDefinition, IConsolePort>? createPort = null)
    { _catalog = catalog; _excludedPorts = excludedPorts; _createPort = createPort ?? (d => new ConsolePort(d.CreatePort())); }

    internal async Task<ConsoleDeviceDefinition> ResolveDeviceAsync(ConsoleDeviceDefinition device, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var excluded = _excludedPorts(device.Id).Concat(_resolvedPorts.Where(p => p.Key != device.Id).Select(p => p.Value)).ToArray();
        if (string.IsNullOrWhiteSpace(device.PortName) && _resolvedPorts.TryGetValue(device.Id, out var previous))
            device = device with { PortName = previous };
        var ports = string.IsNullOrWhiteSpace(device.PortName) ? await _catalog.GetPortsAsync(token) : Array.Empty<SerialPortInfo>();
        var port = ConsolePortDiscovery.Resolve(device, ports, excluded);
        _resolvedPorts[device.Id] = port;
        return device with { PortName = port };
    }
    public Task<string> ExchangeAsync(string port, int baudRate, string command, string terminator, int quietMs, int timeoutMs, CancellationToken token)
        => ExchangeAsync(new ConsoleDeviceDefinition { Id = "legacy", PortName = port, BaudRate = baudRate }, command, terminator, quietMs, timeoutMs, token);

    public Task<string> ExchangeAsync(ConsoleDeviceDefinition device, string command, string terminator, int quietMs, int timeoutMs, CancellationToken token)
    {
        if (timeoutMs is < 100 or > 3600000 || quietMs is < 50 or > 60000)
            throw new InvalidOperationException("Консоль: укажите COM-порт, скорость и допустимые таймауты.");
        return UsePortAsync(device, port =>
        {
            port.DiscardInBuffer();
            port.Write(command + device.LineEnding);
            return ReadResponseAsync(port, terminator, quietMs, timeoutMs, token);
        }, token);
    }

    public Task SendAsync(ConsoleDeviceDefinition device, string command, CancellationToken token) =>
        UsePortAsync(device, port =>
        {
            port.DiscardInBuffer();
            port.Write(command + device.LineEnding);
            return Task.FromResult(true);
        }, token);

    public async Task<string> WaitForTextAsync(ConsoleDeviceDefinition device, string marker, int timeoutMs, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(marker)) throw new InvalidOperationException("Укажите ожидаемую строку консоли.");
        if (timeoutMs is < 100 or > 3600000)
            throw new InvalidOperationException("Ожидание строки: задайте время от 100 до 3600000 мс.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeoutMs);
        try
        {
            return await UsePortAsync(device, port => ReadResponseAsync(port, marker, 0, null, deadline.Token), deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !token.IsCancellationRequested)
        {
            throw new TimeoutException($"За заданное время не появилась строка «{marker}».");
        }
    }

    private async Task<T> UsePortAsync<T>(ConsoleDeviceDefinition device, Func<IConsolePort, Task<T>> action, CancellationToken token)
    {
        device = device with { PortName = device.PortName.Trim() };
        device.Validate(requirePort: true);
        await _gate.WaitAsync(token);
        try
        {
            device = await ResolveDeviceAsync(device, token);
            return await Task.Run(async () =>
            {
                var port = EnsureOpen(device);
                token.ThrowIfCancellationRequested();
                return await action(port);
            }, token);
        }
        finally { _gate.Release(); }
    }

    private static async Task<string> ReadResponseAsync(IConsolePort port, string marker, int quietMs, int? timeoutMs, CancellationToken token)
    {
        marker ??= string.Empty;
        var elapsed = Stopwatch.StartNew();
        var output = new StringBuilder();
        var lastData = 0L;
        while (timeoutMs is not { } timeout || elapsed.ElapsedMilliseconds < timeout)
        {
            token.ThrowIfCancellationRequested();
            var chunk = port.ReadExisting();
            if (chunk.Length > 0)
            {
                if (output.Length + chunk.Length > 1_048_576) throw new InvalidOperationException("Буфер чтения консоли превышает 1 МБ.");
                output.Append(chunk);
                lastData = elapsed.ElapsedMilliseconds;
                if (marker.Length > 0)
                {
                    // A marker can straddle two reads. Recheck only the overlapping tail and the new text.
                    var start = Math.Max(0, output.Length - chunk.Length - marker.Length + 1);
                    if (output.ToString(start, output.Length - start).Contains(marker, StringComparison.Ordinal)) return output.ToString();
                }
            }
            if (output.Length > 0 && marker.Length == 0 && elapsed.ElapsedMilliseconds - lastData >= quietMs) return output.ToString();
            await Task.Delay(25, token);
        }
        token.ThrowIfCancellationRequested();
        if (marker.Length == 0 && output.Length == 0) return string.Empty;
        throw new TimeoutException("Консоль: не получен полный ответ за заданное время.");
    }
    private IConsolePort EnsureOpen(ConsoleDeviceDefinition device)
    {
        if (_port != null && _port.IsOpen && _settings == device) return _port;
        _port?.Dispose();
        _port = _createPort(device);
        try { _port.Open(); }
        catch { _resolvedPorts.Remove(device.Id); _port.Dispose(); _port = null; throw; }
        _settings = device;
        return _port;
    }

    public async Task ConnectAsync(ConsoleDeviceDefinition device, int timeoutMs, CancellationToken token)
    {
        device = device with { PortName = device.PortName.Trim() };
        device.Validate(requirePort: true);
        if (timeoutMs is < 100 or > 3600000)
            throw new InvalidOperationException("Ожидание подключения: задайте время от 100 до 3600000 мс.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeoutMs);
        var locked = false;
        try
        {
            await _gate.WaitAsync(deadline.Token); locked = true;
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();
                try
                {
                    var resolved = await ResolveDeviceAsync(device, deadline.Token);
                    await Task.Run(() => EnsureOpen(resolved), deadline.Token);
                    deadline.Token.ThrowIfCancellationRequested();
                    return;
                }
                catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
                {
                    // The adapter can appear before the OS allows opening it. Retry without sending any bytes.
                    await Task.Delay(1000, deadline.Token);
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException($"«{device.Name}»: USB-UART не подключился за {timeoutMs / 1000.0:g} с. Проверьте питание платы и USB-кабель."); }
        finally { if (locked) _gate.Release(); }
    }
    public void Dispose() { _port?.Dispose(); _port = null; _gate.Dispose(); }
}

internal interface IConsolePort : IDisposable
{
    bool IsOpen { get; }
    void Open();
    void DiscardInBuffer();
    void Write(string text);
    string ReadExisting();
}
internal sealed class ConsolePort(SerialPort port) : IConsolePort
{
    public bool IsOpen => port.IsOpen;
    public void Open() => port.Open();
    public void DiscardInBuffer() => port.DiscardInBuffer();
    public void Write(string text) => port.Write(text);
    public string ReadExisting() => port.ReadExisting();
    public void Dispose() => port.Dispose();
}
