using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Monitoring;
using TestBuilder.Domain.Steps;
using TestBuilder.Tests.Support;
namespace TestBuilder.Tests.StepTests;
public class RepeatForTests
{
    static ForEachSlaveStep Repeat(ITestStep step,int count=3,bool until=false)=>new(1,20,1,true,new(new TestNode(step)),NullLogger.Instance,true,count,"attempt",until,0);
    [Fact] public async Task RepeatsSameSlaveAndRestoresNestedCounter()
    {
        var c=new TestContext(new RegisterState()){CurrentSlaveId=9};c.SetVariable("attempt",99);var seen=new List<int>();
        var f=Repeat(new ActionStep((ctx,ct)=>{Assert.Equal((byte)9,ctx.CurrentSlaveId);seen.Add(ctx.GetVariable<int>("attempt"));return Task.FromResult(StepResult.Next);}));
        Assert.Equal(StepResult.Next,await f.ExecuteAsync(c,default));Assert.Equal(new[]{1,2,3},seen);Assert.Equal(99,c.GetVariable<int>("attempt"));Assert.Equal((byte)9,c.CurrentSlaveId);
    }
    [Fact] public async Task RetryDiscardsFailedAttemptReportAndStopsAfterSuccess()
    {
        var c=new TestContext(new RegisterState());c.AddReportEntry("before",true,"");var attempts=0;
        var f=Repeat(new ActionStep((ctx,ct)=>{var success=++attempts==2;ctx.AddReportEntry("check",success,"");ctx.HasCriticalError=!success;return Task.FromResult(success?StepResult.Next:StepResult.False);}),5,true);
        Assert.Equal(StepResult.Next,await f.ExecuteAsync(c,default));Assert.Equal(2,attempts);Assert.All(c.ReportEntries,r=>Assert.True(r.IsSuccess));Assert.False(c.HasCriticalError);Assert.False(c.Variables.ContainsKey("attempt"));
    }
    [Fact] public async Task ExhaustedRetryAndReportedFailuresCannotReturnSuccess()
    {
        var c=new TestContext(new RegisterState());var attempts=0;
        var f=Repeat(new ActionStep((ctx,ct)=>{attempts++;ctx.AddReportEntry("failed",false,"");return Task.FromResult(StepResult.Next);}),2,true);
        Assert.Equal(StepResult.False,await f.ExecuteAsync(c,default));Assert.Equal(2,attempts);Assert.Single(c.ReportEntries);
    }
    [Fact] public async Task CancellationRestoresCounter()
    {
        var c=new TestContext(new RegisterState()){CurrentSlaveId=7};c.SetVariable("attempt",5);using var cts=new CancellationTokenSource();
        var f=Repeat(new ActionStep((ctx,ct)=>{cts.Cancel();ct.ThrowIfCancellationRequested();return Task.FromResult(StepResult.Next);}));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.ExecuteAsync(c,cts.Token));Assert.Equal(5,c.GetVariable<int>("attempt"));Assert.Equal((byte)7,c.CurrentSlaveId);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EachSelectedIdGetsItsOwnCountAndRetryBudget(bool untilSuccess)
    {
        var seen = new List<(byte Id, int Attempt)>();
        var context = new TestContext(new RegisterState()) { CurrentSlaveId = 12 };
        context.SetVariable("slaveId", (byte)12);
        context.SetVariable("attempt", 44);
        var step = new ActionStep((ctx, _) =>
        {
            var id = ctx.GetVariable<byte>("slaveId");
            Assert.Equal(ctx.CurrentSlaveId, id);
            var attempt = ctx.GetVariable<int>("attempt");
            seen.Add((id, attempt));
            var ok = !untilSuccess || attempt == (id == 3 ? 2 : 3);
            ctx.AddReportEntry($"ID {id}", ok, "");
            return Task.FromResult(ok ? StepResult.Next : StepResult.False);
        });
        var loop = new ForEachSlaveStep(1, 20, 1, true, new(new TestNode(step)), NullLogger.Instance,
            repeatCount: 3, indexVariable: "attempt", untilSuccess: untilSuccess, selectedSlaveIds: [7, 3]);
        Assert.Equal(StepResult.Next, await loop.ExecuteAsync(context, default));
        Assert.Equal(new[] { 1, 2, 3 }.Take(untilSuccess ? 2 : 3), seen.Where(p => p.Id == 3).Select(p => p.Attempt));
        Assert.Equal(new[] { 1, 2, 3 }, seen.Where(p => p.Id == 7).Select(p => p.Attempt));
        Assert.Equal(seen.OrderBy(p => p.Id), seen);
        Assert.Equal(untilSuccess ? 2 : 6, context.ReportEntries.Count);
        Assert.All(context.ReportEntries, entry => Assert.True(entry.IsSuccess));
        Assert.Equal(44, context.GetVariable<int>("attempt"));
        Assert.Equal((byte)12, context.CurrentSlaveId);
        Assert.Equal((byte)12, context.GetVariable<byte>("slaveId"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExhaustedAttemptsRespectStopOnErrorForTheNextDevice(bool stop)
    {
        var seen = new List<byte>();
        var context = new TestContext(new RegisterState());
        var step = new ActionStep((ctx, _) =>
        {
            seen.Add(ctx.CurrentSlaveId!.Value);
            return Task.FromResult(ctx.CurrentSlaveId == 3 ? StepResult.False : StepResult.Next);
        });
        var loop = new ForEachSlaveStep(1, 20, 1, stop, new(new TestNode(step)), NullLogger.Instance,
            repeatCount: 2, untilSuccess: true, selectedSlaveIds: [3, 7]);
        Assert.Equal(stop ? StepResult.False : StepResult.Next, await loop.ExecuteAsync(context, default));
        Assert.Equal(stop ? new byte[] { 3, 3 } : new byte[] { 3, 3, 7 }, seen);
        Assert.Single(context.ReportEntries.Where(entry => !entry.IsSuccess));
        Assert.Null(context.CurrentSlaveId);
        Assert.False(context.Variables.ContainsKey("slaveId"));
        Assert.False(context.Variables.ContainsKey("iteration"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TimeoutCancelsTheBodyBeforeMovingToAnotherDevice(bool stop)
    {
        var c = new TestContext(new RegisterState()) { CurrentSlaveId = 12 };
        c.SetVariable("iteration", 42);
        c.AddReportEntry("before", true, "");
        var seen = new List<byte>();
        var cleaned = false;
        var body = new ActionStep(async (ctx, token) =>
        {
            seen.Add(ctx.CurrentSlaveId!.Value);
            if (ctx.CurrentSlaveId == 3)
            {
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { cleaned = true; }
            }
            Assert.True(cleaned);
            token.ThrowIfCancellationRequested();
            return StepResult.Next;
        });
        var loop = new ForEachSlaveStep(1, 20, 1, stop, new(new TestNode(body)), NullLogger.Instance,
            repeatCount: 3, untilSuccess: true, selectedSlaveIds: [3, 7], retryTimeoutSeconds: 1);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        Assert.Equal(stop ? StepResult.False : StepResult.Next, await loop.ExecuteAsync(c, guard.Token));
        Assert.True(cleaned);
        Assert.Equal(stop ? new byte[] { 3 } : new byte[] { 3, 7 }, seen);
        Assert.Equal(2, c.ReportEntries.Count);
        var failure = Assert.Single(c.ReportEntries.Where(r => !r.IsSuccess));
        Assert.Contains("устройство 3", failure.Name);
        Assert.Contains("1 с", failure.Value);
        Assert.Equal(TestErrorCode.Loop, failure.ErrorCode);
        Assert.Equal(stop, c.Failure != null);
        Assert.Equal(42, c.GetVariable<int>("iteration"));
        Assert.Equal((byte)12, c.CurrentSlaveId);
        Assert.False(c.Variables.ContainsKey("slaveId"));
    }

    [Fact]
    public async Task TimeoutIncludesDelayAndDiscardsIntermediateFailure()
    {
        var c = new TestContext(new RegisterState());
        var attempts = 0;
        var body = new ActionStep((ctx, _) =>
        {
            attempts++;
            ctx.AddReportEntry("intermediate", false, "");
            return Task.FromResult(StepResult.False);
        });
        var loop = new ForEachSlaveStep(1, 20, 1, true, new(new TestNode(body)), NullLogger.Instance,
            repeatOnSameSlave: true, repeatCount: 3, untilSuccess: true, repeatDelayMs: 10000, retryTimeoutSeconds: 1);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        Assert.Equal(StepResult.False, await loop.ExecuteAsync(c, guard.Token));
        Assert.Equal(1, attempts);
        Assert.Contains("Время ожидания истекло", Assert.Single(c.ReportEntries).Value);
    }

    [Fact]
    public async Task ManualStopDuringTimedRetryRemainsCancellation()
    {
        var c = new TestContext(new RegisterState());
        using var stop = new CancellationTokenSource();
        var body = new ActionStep((_, token) =>
        {
            stop.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(StepResult.Next);
        });
        var loop = new ForEachSlaveStep(1, 20, 1, false, new(new TestNode(body)), NullLogger.Instance,
            repeatCount: 3, untilSuccess: true, selectedSlaveIds: [3, 7], retryTimeoutSeconds: 60);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop.ExecuteAsync(c, stop.Token));
        Assert.Empty(c.ReportEntries);
        Assert.Null(c.CurrentSlaveId);
    }

    sealed class ActionStep(Func<TestContext,CancellationToken,Task<StepResult>> action):ITestStep{public Task<StepResult> ExecuteAsync(TestContext c,CancellationToken ct)=>action(c,ct);}
}
