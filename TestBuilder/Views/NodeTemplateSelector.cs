using Avalonia.Controls;
using Avalonia.Controls.Templates;
using TestBuilder.ViewModels.StepVM;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.Views
{
    public class NodeTemplateSelector : IDataTemplate
    {
        public IDataTemplate? SerialConsoleTemplate { get; set; }
        public IDataTemplate? RunProgramTemplate { get; set; }
        public IDataTemplate? ParseResponseTemplate { get; set; }
        public IDataTemplate? CheckLedColorTemplate { get; set; }
        public IDataTemplate? DefaultTemplate { get; set; }
        public IDataTemplate? LegacyNodeTemplate { get; set; }

        public IDataTemplate? ModbusWriteTemplate { get; set; }

        public IDataTemplate? CheckRegisterRangeTemplate { get; set; }

        public IDataTemplate? DelayTemplate { get; set; }

        public IDataTemplate? LabelTemplate { get; set; }

        public IDataTemplate? RegisterLoopTemplate { get; set; }

        public IDataTemplate? ForEachSlaveTemplate { get; set; }

        public IDataTemplate? SubtestTemplate { get; set; }

        public IDataTemplate? CheckVariableEqualityTemplate { get; set; }

        public IDataTemplate? CheckVariableRangeTemplate { get; set; }

        public IDataTemplate? ClearArpCacheTemplate { get; set; }

        public IDataTemplate? GetSerialNumberTemplate { get; set; }

        public IDataTemplate? SetProMacTemplate { get; set; }
        public IDataTemplate? SetPswMacTemplate { get; set; }
        public IDataTemplate? UpdatePswFirmwareTemplate { get; set; }

        public IDataTemplate? RunDataTestTemplate { get; set; }

        public IDataTemplate? ReadHttpVariableTemplate { get; set; }

        public IDataTemplate? BuildMacFromSerialTemplate { get; set; }

        public IDataTemplate? CompareVariablesTemplate { get; set; }

        public IDataTemplate? WaitVariableUntilTemplate { get; set; }

        public IDataTemplate? BuildTestReportTemplate { get; set; }

        public IDataTemplate? PrintLabelTemplate { get; set; }

        public IDataTemplate? SendTestReportTemplate { get; set; }

        public IDataTemplate? WaitUntilTemplate { get; set; }

        public IDataTemplate? OperatorActionTemplate { get; set; }

        public IDataTemplate? SelfTestCheckTemplate { get; set; }

        public Control? Build(object? param)
        {
            var result = BuildCard(param);
            if (result is Nodify.Node card && param is NodeViewModel node)
                LoopField.Configure(card, node, BuildCard);
            return result;
        }

        private Control? BuildCard(object? param)
        {
            return param switch
            {
                LegacyNodeViewModel => LegacyNodeTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                SerialConsoleNodeViewModel => SerialConsoleTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                RunProgramNodeViewModel => RunProgramTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                ParseResponseNodeViewModel => ParseResponseTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                CheckLedColorNodeViewModel => CheckLedColorTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                ModbusWriteNodeViewModel => ModbusWriteTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                CheckRegisterRangeNodeViewModel => CheckRegisterRangeTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                WaitUntilNodeViewModel => WaitUntilTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                DelayNodeViewModel => DelayTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                LabelNodeViewModel => LabelTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                SubtestNodeViewModel => SubtestTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                RegisterLoopNodeViewModel => RegisterLoopTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                ForEachSlaveNodeViewModel => ForEachSlaveTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                SelfTestCheckNodeViewModel => SelfTestCheckTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                CheckVariableEqualityNodeViewModel => CheckVariableEqualityTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                CheckVariableRangeNodeViewModel => CheckVariableRangeTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                ClearArpCacheNodeViewModel => ClearArpCacheTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                GetSerialNumberFromServerNodeViewModel => GetSerialNumberTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                SetProMacNodeViewModel => SetProMacTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                SetPswMacNodeViewModel => SetPswMacTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                UpdatePswFirmwareNodeViewModel => UpdatePswFirmwareTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                RunDataTestNodeViewModel => RunDataTestTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                ReadHttpVariableNodeViewModel => ReadHttpVariableTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                BuildMacFromSerialNodeViewModel => BuildMacFromSerialTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                CompareVariablesNodeViewModel => CompareVariablesTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                WaitVariableUntilNodeViewModel => WaitVariableUntilTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                BuildTestReportNodeViewModel => BuildTestReportTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                PrintLabelNodeViewModel => PrintLabelTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                SendTestReportNodeViewModel => SendTestReportTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                OperatorActionNodeViewModel => OperatorActionTemplate?.Build(param) ?? DefaultTemplate?.Build(param),
                _ => DefaultTemplate?.Build(param)
            };
        }

        public bool Match(object? data) => true;
    }
}
