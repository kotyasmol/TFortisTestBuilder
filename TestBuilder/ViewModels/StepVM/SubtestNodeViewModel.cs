using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.Specialized;
using System.Linq;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.ViewModels.StepVM
{
    public partial class SubtestNodeViewModel : CompositeNodeViewModel
    {
        private const string SubtestTitle = "Подтест";
        protected override string NodeTypeTitle => SubtestTitle;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(EditorName))]
        private string name = SubtestTitle;

        // Keep editing the same property when a legacy caption is cleared and retyped.
        private bool _editingCustomName;
        private bool UsesCustomName => _editingCustomName || !string.IsNullOrWhiteSpace(CustomName);
        public override string EditorName
        {
            get => UsesCustomName ? CustomName : Name;
            set
            {
                _editingCustomName = UsesCustomName;
                if (_editingCustomName) CustomName = value;
                else Name = value;
            }
        }

        public override string[] DisplayedLoopFields => LoopFields.Contains(nameof(Name))
            ? LoopFields.Select(key => key == nameof(Name) ? nameof(CustomName) : key).Distinct().ToArray()
            : LoopFields;

        [ObservableProperty]
        private string description = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsInactive))]
        [NotifyPropertyChangedFor(nameof(NodeColorBrush))]
        [NotifyPropertyChangedFor(nameof(NodeHeaderTextBrush))]
        private bool isEnabled = true;

        public override bool IsInactive => !IsEnabled;

        [ObservableProperty]
        private bool stopOnError = true;

        [ObservableProperty]
        private bool runOnFailure;

        [ObservableProperty]
        private int? failureOrder;

        [ObservableProperty]
        private int stepCount;

        [ObservableProperty]
        private int currentStepIndex;

        [ObservableProperty]
        private string progressText = string.Empty;

        public bool HasProgress => !string.IsNullOrWhiteSpace(ProgressText);

        public ConnectorViewModel In { get; }

        public ConnectorViewModel SuccessOut { get; }

        public ConnectorViewModel ErrorOut { get; }

        public SubtestNodeViewModel()
        {
            Title = Name;
            BodyGraph.Title = Name;

            In = new ConnectorViewModel { Title = "In" };
            SuccessOut = new ConnectorViewModel { Title = "Success" };
            ErrorOut = new ConnectorViewModel { Title = "Error" };

            AddInput(In);
            AddOutput(SuccessOut);
            AddOutput(ErrorOut);

            EnsureDefaultBodyNodes();
            BodyGraph.Nodes.CollectionChanged += OnBodyGraphNodesChanged;
            RefreshStepCount();
        }

        partial void OnNameChanged(string value)
        {
            var title = string.IsNullOrWhiteSpace(value) ? SubtestTitle : value;
            Title = title;
            BodyGraph.Title = title;
        }

        partial void OnProgressTextChanged(string value)
        {
            OnPropertyChanged(nameof(HasProgress));
        }

        public override void EnsureDefaultBodyNodes()
        {
            if (!BodyGraph.Nodes.Any(n => n is StartNodeViewModel))
            {
                BodyGraph.Nodes.Add(new StartNodeViewModel
                {
                    Location = new Point(100, 120)
                });
            }

            if (!BodyGraph.Nodes.Any(n => n is EndNodeViewModel))
            {
                BodyGraph.Nodes.Add(new EndNodeViewModel
                {
                    Location = new Point(560, 120)
                });
            }

            RefreshStepCount();
        }

        public void RefreshStepCount()
        {
            StepCount = BodyGraph.Nodes.Count(IsCountedStep);
        }

        public void BeginProgress()
        {
            RefreshStepCount();
            CurrentStepIndex = 0;
            ProgressText = StepCount == 0
                ? "\u041D\u0435\u0442 \u0448\u0430\u0433\u043E\u0432"
                : $"0/{StepCount}";
        }

        public void UpdateProgress(NodeViewModel node)
        {
            if (!BodyGraph.Nodes.Contains(node) || !IsCountedStep(node))
                return;

            RefreshStepCount();
            CurrentStepIndex = CurrentStepIndex >= StepCount
                ? StepCount
                : CurrentStepIndex + 1;
            ProgressText = $"{CurrentStepIndex}/{StepCount}: {node.DisplayTitle}";
        }

        public void EndProgress()
        {
            CurrentStepIndex = 0;
            ProgressText = string.Empty;
        }

        private void OnBodyGraphNodesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            RefreshStepCount();
        }

        private static bool IsCountedStep(NodeViewModel node) =>
            node is not StartNodeViewModel &&
            node is not EndNodeViewModel &&
            node is not BodyStartNodeViewModel &&
            node is not BodyEndNodeViewModel;

        public override NodeViewModel Clone() => new SubtestNodeViewModel
        {
            Name = Name,
            Description = Description,
            IsEnabled = IsEnabled,
            StopOnError = StopOnError,
            RunOnFailure = RunOnFailure,
            FailureOrder = FailureOrder
        };
    }
}
