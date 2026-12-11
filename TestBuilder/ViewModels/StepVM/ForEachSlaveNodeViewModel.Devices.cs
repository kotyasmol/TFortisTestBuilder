using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TestBuilder.Domain.Modbus;

namespace TestBuilder.ViewModels.StepVM;

public sealed record LoopTarget(byte[]? Ids, bool KeepAddress, bool? Single = null)
{
    // Keep the other tab only while editing. Undo restores both choices atomically.
    internal LoopTarget? OtherMode { get; init; }
}

public sealed record LoopDeviceChoice(byte? Id, string Label, bool Missing = false);

public sealed class LoopDeviceRow(ForEachSlaveNodeViewModel owner, byte id, string name, bool missing) : ObservableObject
{
    public byte Id => id;
    public string Name => name;
    public string Label => $"ID {Id} · {Name}";
    public bool Missing => missing;
    public bool Selected
    {
        get => owner.DeviceIds.Contains(Id);
        set
        {
            if (owner.IsSingleDevice || value == Selected) return;
            owner.SetMultipleIds(value
                ? owner.DeviceIds.Append(Id).Order().ToArray()
                : owner.DeviceIds.Where(i => i != Id).ToArray());
        }
    }

    internal void Refresh() => OnPropertyChanged(nameof(Selected));
}

public partial class ForEachSlaveNodeViewModel
{
    // Keep range profiles intact until the first switch is changed.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSlaveIds), nameof(RepeatOnSameSlave))]
    private LoopTarget deviceTarget = new(null, false);

    public byte[]? SelectedSlaveIds
    {
        get => DeviceTarget.Ids;
        set => DeviceTarget = DeviceTarget with { Ids = value };
    }

    public bool RepeatOnSameSlave
    {
        get => DeviceTarget.KeepAddress;
        set => DeviceTarget = DeviceTarget with { KeepAddress = value };
    }

    public bool IsSingleDevice => RepeatOnSameSlave || (DeviceTarget.Single ?? DeviceIds.Length <= 1);

    [RelayCommand]
    private void ChooseSingleDevice() => ChangeMode(true);

    [RelayCommand]
    private void ChooseMultipleDevices() => ChangeMode(false);

    private void ChangeMode(bool single)
    {
        if (single == IsSingleDevice) return;
        var current = DeviceTarget with { OtherMode = null };
        var next = DeviceTarget.OtherMode;
        var carryOne = !RepeatOnSameSlave && DeviceIds.Length == 1;
        if (next == null || (carryOne && next is { Single: null, KeepAddress: false, Ids.Length: 0 }))
        {
            // Never guess which of several connected devices the user meant.
            byte[] ids = carryOne ? [DeviceIds[0]] : [];
            next = new LoopTarget(ids, false, single);
        }
        DeviceTarget = next with { OtherMode = current };
    }

    internal void SetMultipleIds(byte[] ids)
    {
        if (!IsSingleDevice)
            DeviceTarget = DeviceTarget with { Ids = ids, Single = false };
    }

    private static readonly LoopDeviceChoice NoAddress = new(null, "Выполнять без выбора ID");
    public LoopDeviceChoice[] SingleDeviceOptions { get; private set; } = [NoAddress];
    public LoopDeviceChoice? SingleDevice
    {
        get => !IsSingleDevice ? null : RepeatOnSameSlave ? NoAddress :
            DeviceIds.Length == 1 ? SingleDeviceOptions.FirstOrDefault(d => d.Id == DeviceIds[0]) : null;
        set
        {
            // Rebuilding ItemsSource can clear the ComboBox temporarily.
            if (!IsSingleDevice || value == null || value == SingleDevice || !SingleDeviceOptions.Contains(value)) return;
            DeviceTarget = DeviceTarget with
            {
                Ids = value.Id is byte id ? [id] : [], KeepAddress = value.Id == null, Single = true
            };
        }
    }

    internal byte[] DeviceIds { get; private set; } = [];

    // Old pins on a nested loop now expose the single device list, without rewriting stored keys on open.
    public override string[] DisplayedLoopFields => LoopFields.Any(IsDeviceField)
        ? LoopFields.Select(key => IsDeviceField(key) ? nameof(SelectedSlaveIds) : key).Distinct().ToArray()
        : LoopFields;
    private static bool IsDeviceField(string key) => key is nameof(FromSlaveId) or nameof(ToSlaveId) or nameof(Step) or nameof(RepeatOnSameSlave);
    private const int DevicesPerPage = 12;
    private int _devicePage;
    public LoopDeviceRow[] DeviceRows { get; private set; } = [];
    public LoopDeviceRow[] VisibleDeviceRows { get; private set; } = [];
    private int DevicePageCount => Math.Max(1, (DeviceRows.Length + DevicesPerPage - 1) / DevicesPerPage);
    public bool HasDevicePages => DevicePageCount > 1;
    public string DevicePageLabel => $"Страница {_devicePage + 1} из {DevicePageCount}";
    private bool CanGoBack => _devicePage > 0;
    private bool CanGoForward => _devicePage + 1 < DevicePageCount;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void PreviousDevicePage() => ShowDevicePage(_devicePage - 1);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void NextDevicePage() => ShowDevicePage(_devicePage + 1);

    private void ShowDevicePage(int page)
    {
        _devicePage = Math.Clamp(page, 0, DevicePageCount - 1);
        VisibleDeviceRows = DeviceRows.Skip(_devicePage * DevicesPerPage).Take(DevicesPerPage).ToArray();
        OnPropertyChanged(nameof(VisibleDeviceRows));
        OnPropertyChanged(nameof(DevicePageLabel));
        OnPropertyChanged(nameof(HasDevicePages));
        PreviousDevicePageCommand.NotifyCanExecuteChanged();
        NextDevicePageCommand.NotifyCanExecuteChanged();
    }

    public bool HasDevices => DeviceRows.Length > 0;
    public bool HasAvailableDevices => DeviceRows.Any(r => !r.Missing);
    public bool HasSelection => DeviceIds.Length > 0;
    public string DeviceSummary => $"Выбрано {DeviceIds.Length} из {DeviceRows.Length}";
    public string DeviceSource => IsConnected ? "На стенде" : "Из профиля";

    partial void OnDeviceTargetChanged(LoopTarget value)
    {
        RefreshDevices();
        RefreshRepeatLabels();
    }
    partial void OnFromSlaveIdChanged(byte value) => RefreshDevices();
    partial void OnToSlaveIdChanged(byte value) => RefreshDevices();
    partial void OnStepChanged(byte value) => RefreshDevices();
    protected override void OnSlavesLoaded() => RefreshDevices();

    private void RefreshDevices()
    {
        DeviceIds = LoopDevices.Resolve(FromSlaveId, ToSlaveId, Step, SelectedSlaveIds);
        var devices = new SortedDictionary<byte, string>();
        if (IsConnected)
        {
            foreach (var device in AvailableSlaves) devices[device.SlaveId] = device.DeviceType;
        }
        else if (RegisterReferenceHardware != null)
        {
            foreach (var device in RegisterReferenceHardware.Devices) devices[device.SlaveId] = device.Name;
        }

        // Retain unavailable selections visibly, even after changing the hardware or disconnecting.
        var choices = devices.Select(d => (Id: d.Key, Name: d.Value, Missing: false))
            .Concat(DeviceIds.Where(id => !RepeatOnSameSlave && !devices.ContainsKey(id)).Select(id =>
                (Id: id, Name: IsConnected ? "Нет на стенде" : "Нет в профиле", Missing: true))).ToArray();
        if (choices.SequenceEqual(DeviceRows.Select(row => (row.Id, row.Name, row.Missing))))
        {
            foreach (var row in DeviceRows) row.Refresh();
        }
        else
        {
            DeviceRows = choices.Select(d => new LoopDeviceRow(this, d.Id, d.Name, d.Missing)).ToArray();
            SingleDeviceOptions = DeviceRows.Select(row => new LoopDeviceChoice(row.Id, row.Label, row.Missing))
                .Append(NoAddress).ToArray();
            ShowDevicePage(_devicePage);
            OnPropertyChanged(nameof(DeviceRows));
            OnPropertyChanged(nameof(SingleDeviceOptions));
        }
        OnPropertyChanged(nameof(IsSingleDevice));
        OnPropertyChanged(nameof(SingleDevice));
        OnPropertyChanged(nameof(HasDevices));
        OnPropertyChanged(nameof(HasAvailableDevices));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(DeviceSummary));
        OnPropertyChanged(nameof(RunSummary));
        OnPropertyChanged(nameof(DeviceSource));
    }

    [RelayCommand]
    private void SelectAllDevices()
    {
        var ids = DeviceRows.Where(row => !row.Missing).Select(row => row.Id).ToArray();
        if (!ids.SequenceEqual(DeviceIds)) SetMultipleIds(ids);
    }

    [RelayCommand]
    private void ClearDevices()
    {
        if (HasSelection) SetMultipleIds([]);
    }

    public bool ShowDeviceModes => this is not RegisterLoopNodeViewModel;

    internal virtual void ValidateDeviceSelection()
    {
        ValidateRepeats();
        if (RepeatOnSameSlave) return;
        if (IsSingleDevice && DeviceIds.Length != 1)
            throw new InvalidOperationException($"Цикл «{DisplayTitle}»: выберите одно устройство или «Выполнять без выбора ID».");
        if (SelectedSlaveIds == null) return;
        if (!HasSelection) throw new InvalidOperationException($"Цикл «{DisplayTitle}»: выберите хотя бы одно устройство.");
        if (SelectedSlaveIds.Any(id => id is < 1 or > 247))
            throw new InvalidOperationException($"Цикл «{DisplayTitle}»: допустимы ID от 1 до 247.");
        if (IsConnected && DeviceRows.Any(row => row.Missing))
            throw new InvalidOperationException($"Цикл «{DisplayTitle}»: на стенде нет устройств с ID {string.Join(", ", DeviceRows.Where(row => row.Missing).Select(row => row.Id))}. Проверьте подключение или выбор устройств.");
    }
}
