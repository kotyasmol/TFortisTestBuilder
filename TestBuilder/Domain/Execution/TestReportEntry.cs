namespace TestBuilder.Domain.Execution
{
    public sealed record TestReportEntry(
        string Name,
        bool IsSuccess,
        string Value)
    {
        internal bool ExcludedFromAutomaticReport { get; init; }
        internal TestErrorCode? ErrorCode { get; init; }
    }
}
