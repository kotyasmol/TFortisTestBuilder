using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Linq;
using TestBuilder.ViewModels.Graphs;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.ViewModels.StepVM
{
    public sealed record LoopFieldGroup(NodeViewModel Node, string Path, string[] Fields);

    /// <summary>
    /// Составная нода цикла по выбранным устройствам Modbus.
    /// Снаружи выглядит как один блок, внутри содержит отдельный редактируемый граф действий.
    /// </summary>
    public partial class ForEachSlaveNodeViewModel : CompositeNodeViewModel
    {
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasLoopGroups))]
        private LoopFieldGroup[] loopGroups = System.Array.Empty<LoopFieldGroup>();
        public bool HasLoopGroups => LoopGroups.Length > 0;

        [ObservableProperty]
        private byte fromSlaveId = 1;

        [ObservableProperty]
        private byte toSlaveId = 20;

        [ObservableProperty]
        private byte step = 1;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(RunSummary))]
        private bool stopOnError = true;

        [ObservableProperty] private int repeatCount = 1;
        [ObservableProperty] private string indexVariable = "iteration";
        [ObservableProperty] private bool untilSuccess;
        [ObservableProperty] private int repeatDelayMs;
        internal const int DefaultRetryTimeoutSeconds = 60;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(RunSummary), nameof(TimeoutInputSeconds))]
        private int? retryTimeoutSeconds = DefaultRetryTimeoutSeconds;

        public ConnectorViewModel In { get; }

        public ConnectorViewModel SuccessOut { get; }

        public ConnectorViewModel ErrorOut { get; }

        public ForEachSlaveNodeViewModel()
        {
            Title = "Цикл For";
            BodyGraph.Title = "Тело цикла";
            BodyGraph.UsesBodyBoundaryNodes = true;

            In = new ConnectorViewModel { Title = "In" };
            SuccessOut = new ConnectorViewModel { Title = "True" };
            ErrorOut = new ConnectorViewModel { Title = "False" };

            AddInput(In);
            AddOutput(SuccessOut);
            AddOutput(ErrorOut);

            EnsureDefaultBodyNodes();
            RefreshDevices();
        }

        public override void EnsureDefaultBodyNodes()
        {
            if (!BodyGraph.Nodes.Any(n => n is BodyStartNodeViewModel))
            {
                BodyGraph.Nodes.Add(new BodyStartNodeViewModel
                {
                    Location = new Point(100, 120)
                });
            }

            if (!BodyGraph.Nodes.Any(n => n is BodyEndNodeViewModel))
            {
                BodyGraph.Nodes.Add(new BodyEndNodeViewModel
                {
                    Location = new Point(560, 120)
                });
            }
        }

        public override NodeViewModel Clone() => new ForEachSlaveNodeViewModel
        {
            FromSlaveId = FromSlaveId,
            ToSlaveId = ToSlaveId,
            Step = Step,
            DeviceTarget = new LoopTarget(SelectedSlaveIds?.ToArray(), RepeatOnSameSlave, DeviceTarget.Single),
            StopOnError = StopOnError,
            RepeatCount = RepeatCount,
            InactiveRepeatCount = InactiveRepeatCount,
            IndexVariable = IndexVariable,
            UntilSuccess = UntilSuccess,
            RetryTimeoutSeconds = RetryTimeoutSeconds,
            RepeatDelayMs = RepeatDelayMs
        };
    }
}
