using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class WorkflowExecutionSessionTests
{
    [Fact]
    public async Task BreakpointWaitsForResumeAndOneStepPausesBeforeTheFollowingAction()
    {
        using var session = new WorkflowExecutionSession();
        var variables = new Dictionary<string, string>();
        var first = new CustomWorkflowStep { Breakpoint = true };
        var pending = session.BeforeStepAsync(first, 0, variables);
        Assert.True(session.IsPaused); Assert.False(pending.IsCompleted);
        session.Continue(oneStep: true); await pending;
        var second = session.BeforeStepAsync(new CustomWorkflowStep(), 1, variables);
        Assert.True(session.IsPaused); Assert.False(second.IsCompleted);
        session.Continue(); await second;
        Assert.False(session.IsPaused);
        await session.BeforeStepAsync(new CustomWorkflowStep(), 2, variables);
    }

    [Fact]
    public async Task StopUnblocksAPausedRunAndPreventsAnyFurtherStep()
    {
        using var session = new WorkflowExecutionSession(); session.Pause();
        var pending = session.BeforeStepAsync(new CustomWorkflowStep(), 0, new Dictionary<string, string>());
        session.Stop();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.BeforeStepAsync(new CustomWorkflowStep(), 1, new Dictionary<string, string>()));
    }

    [Fact]
    public void DiagnosticsMaskSecretsAndSnapshotVariablesWithoutMutatingTheRun()
    {
        using var session = new WorkflowExecutionSession(); session.SecretNames.Add("password");
        WorkflowStepProgress? report = null; session.Progress += value => report = value;
        var variables = new Dictionary<string, string> { ["password"] = "secret", ["nome"] = "Ana" };
        session.Report(new CustomWorkflowStep(), 2, "succeeded", 25, "Concluída: secret", variables);
        Assert.Equal("••••••", report!.Variables["password"]); Assert.Equal("Ana", report.Variables["nome"]);
        Assert.DoesNotContain("secret", report.Message);
        variables["nome"] = "Bia";
        Assert.Equal("Ana", report.Variables["nome"]); Assert.Equal("secret", variables["password"]);
    }
}
