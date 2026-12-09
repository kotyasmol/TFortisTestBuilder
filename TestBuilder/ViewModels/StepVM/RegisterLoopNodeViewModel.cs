using System;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using TestBuilder.Domain.Modbus;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.ViewModels.StepVM;

public abstract partial class RegisterLoopNodeViewModel : ForEachSlaveNodeViewModel
{
    protected RegisterLoopNodeViewModel(string title)
    {
        Title = title;
        DeviceTarget = new LoopTarget([], false, false);
        BodyGraph.Connections.Add(new ConnectionViewModel(BodyGraph.Nodes[0].Output[0], BodyGraph.Nodes[1].Input[0]));
    }

    protected abstract NodeViewModel CreateRow();
    protected abstract bool Accepts(NodeViewModel row);
    protected abstract RegisterLoopNodeViewModel CreateLoop();
    public abstract string AddRowCaption { get; }

    // The row order is also the execution order. Keeping the ordinary Modbus steps
    // lets the compiler, report builder and parallel resource checks inspect them.
    public NodeViewModel[] RegisterRows
    {
        get => BodyGraph.Nodes.Where(n => n is not (BodyStartNodeViewModel or BodyEndNodeViewModel)).ToArray();
        set
        {
            if (value.Distinct().Count() != value.Length || !value.All(Accepts))
                throw new ArgumentException("Некорректные строки регистров.", nameof(value));
            var nodes = BodyGraph.Nodes;
            var start = nodes.OfType<BodyStartNodeViewModel>().Single();
            var end = nodes.OfType<BodyEndNodeViewModel>().Single();
            var sequence = value.Prepend<NodeViewModel>(start).Append(end).ToArray();
            foreach (var old in RegisterRows.Except(value).ToArray()) nodes.Remove(old);
            for (var i = 0; i < sequence.Length; i++)
            {
                var index = nodes.IndexOf(sequence[i]);
                if (index < 0) nodes.Insert(i, sequence[i]);
                else if (index != i) nodes.Move(index, i);
            }
            var links = sequence.Zip(sequence.Skip(1), (a, b) => (a.Output[0], b.Input[0])).ToArray();
            var edges = BodyGraph.Connections;
            foreach (var old in edges.Where(e => !links.Contains((e.Source, e.Target))).ToArray())
            {
                edges.Remove(old);
                old.Source.IsConnected = old.Target.IsConnected = false;
            }
            foreach (var (source, target) in links)
                if (!edges.Any(e => e.Source == source && e.Target == target))
                    edges.Add(new ConnectionViewModel(source, target));
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void AddRegister() => RegisterRows = RegisterRows.Append(CreateRow()).ToArray();

    [RelayCommand]
    private void RemoveRegister(NodeViewModel row)
    {
        if (RegisterRows.Contains(row)) RegisterRows = RegisterRows.Where(r => r != row).ToArray();
    }

    internal bool HasSupportedBody()
    {
        var rows = RegisterRows;
        if (!rows.All(Accepts) || BodyGraph.Nodes.Count(n => n is BodyStartNodeViewModel) != 1 ||
            BodyGraph.Nodes.Count(n => n is BodyEndNodeViewModel) != 1) return false;
        var sequence = rows.Prepend<NodeViewModel>(BodyGraph.Nodes.OfType<BodyStartNodeViewModel>().Single())
            .Append(BodyGraph.Nodes.OfType<BodyEndNodeViewModel>().Single()).ToArray();
        return BodyGraph.Connections.Count == sequence.Length - 1 &&
            sequence.Zip(sequence.Skip(1), (a, b) => BodyGraph.Connections.Any(e =>
                e.Source == a.Output[0] && e.Target == b.Input[0] && e.RecoversFailureOf == null)).All(link => link);
    }

    internal override void ValidateDeviceSelection()
    {
        base.ValidateDeviceSelection();
        var rows = RegisterRows;
        if (SelectedSlaveIds == null || RepeatOnSameSlave || !HasSupportedBody())
            throw new InvalidOperationException($"«{DisplayTitle}»: проверьте устройства и строки регистров.");
        if (rows.Length == 0) throw new InvalidOperationException($"«{DisplayTitle}»: добавьте хотя бы один регистр.");
        foreach (var row in rows)
        {
            if (row is CheckRegisterRangeNodeViewModel check && check.Min > check.Max)
                throw new InvalidOperationException($"Регистр {check.Address}: минимум больше максимума.");
            if (row is ModbusWriteNodeViewModel { RegisterArea: ModbusArea.Coil, Value: > 1 } coil)
                throw new InvalidOperationException($"Регистр Coil {coil.Address}: введите 0 или 1.");
        }
    }

    public override NodeViewModel Clone()
    {
        var copy = CreateLoop();
        copy.DeviceTarget = new LoopTarget(SelectedSlaveIds?.ToArray(), false, false);
        copy.RegisterRows = RegisterRows.Select(r => r.Clone()).ToArray();
        return copy;
    }
}

public sealed class WriteRegistersLoopNodeViewModel() : RegisterLoopNodeViewModel("Запись по устройствам")
{
    public override string AddRowCaption => "Добавить запись";
    protected override RegisterLoopNodeViewModel CreateLoop() => new WriteRegistersLoopNodeViewModel();
    protected override NodeViewModel CreateRow() => new ModbusWriteNodeViewModel { UseCurrentSlaveId = true };
    protected override bool Accepts(NodeViewModel row) => row is ModbusWriteNodeViewModel { UseCurrentSlaveId: true, RunOnlyOnFirstRun: false };
}

public sealed class CheckRegistersLoopNodeViewModel() : RegisterLoopNodeViewModel("Проверка по устройствам")
{
    public override string AddRowCaption => "Добавить проверку";
    protected override RegisterLoopNodeViewModel CreateLoop() => new CheckRegistersLoopNodeViewModel();
    protected override NodeViewModel CreateRow() => new CheckRegisterRangeNodeViewModel { UseCurrentSlaveId = true, LiveRead = true };
    protected override bool Accepts(NodeViewModel row) => row is CheckRegisterRangeNodeViewModel { UseCurrentSlaveId: true, LiveRead: true, RunOnlyOnFirstRun: false };
}
