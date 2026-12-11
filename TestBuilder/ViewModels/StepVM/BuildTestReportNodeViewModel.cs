using CommunityToolkit.Mvvm.ComponentModel;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Steps;
using TestBuilder.Services;
using TestBuilder.Services.Logging;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.ViewModels.StepVM
{
    public partial class BuildTestReportNodeViewModel : NodeViewModel
    {
        [ObservableProperty] private string reportVariableName = "TestReportText";
        [ObservableProperty] private string serialVariableName = "SerialNumber";
        [ObservableProperty] private string expectedSerialPrefix = string.Empty;
        [ObservableProperty] private string testType = "production";
        [ObservableProperty] private bool includeAllVariables;

        public ConnectorViewModel In { get; }
        public ConnectorViewModel TrueOut { get; }
        public ConnectorViewModel FalseOut { get; }

        public BuildTestReportNodeViewModel()
        {
            Title = "Build Test Report";

            In = new ConnectorViewModel { Title = "In", Parent = this };
            TrueOut = new ConnectorViewModel { Title = "True", Parent = this };
            FalseOut = new ConnectorViewModel { Title = "False", Parent = this };

            Input.Add(In);
            Output.Add(TrueOut);
            Output.Add(FalseOut);
        }

        internal ReportPayloadSnapshot? LastBuiltReport { get; private set; }

        public ITestStep CreateStep(ILogger logger, ReportTemplate? template = null) =>
            new BuildTestReportStep(
                logger,
                ReportVariableName,
                AppSettings.Instance.StandId,
                SerialVariableName,
                App.StartupSessionId,
                TestType,
                IncludeAllVariables,
                template,
                ExpectedSerialPrefix)
            {
                ExcludedFields = ExcludedReportEntries,
                ReportBuilt = (text, rtl) => LastBuiltReport = ReportPayloadSnapshot.Create(text, rtl, App.StartupSessionId)
            };

        public override NodeViewModel Clone() => new BuildTestReportNodeViewModel
        {
            ReportVariableName = ReportVariableName,
            SerialVariableName = SerialVariableName,
            ExpectedSerialPrefix = ExpectedSerialPrefix,
            TestType = TestType,
            IncludeAllVariables = IncludeAllVariables
        };
    }
}
