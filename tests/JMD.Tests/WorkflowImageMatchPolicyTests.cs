using System.Drawing;
using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class WorkflowImageMatchPolicyTests
{
    [Fact]
    public void VisualTargetMustBeUniqueAndReturnsItsCenter()
    {
        var screen = new byte[20 * 12 * 4]; new Random(42).NextBytes(screen);
        var template = new byte[4 * 4 * 4]; new Random(7).NextBytes(template);
        Insert(3, 2);
        Assert.Equal(new Point(5, 4), WorkflowImageMatchPolicy.FindUnique(screen, 20, 12, template, 4, 4));
        Insert(12, 6);
        Assert.Null(WorkflowImageMatchPolicy.FindUnique(screen, 20, 12, template, 4, 4));
        void Insert(int x, int y)
        {
            for (var row = 0; row < 4; row++) Array.Copy(template, row * 16, screen, ((y + row) * 20 + x) * 4, 16);
        }
    }

    [Fact]
    public void MissingOrOversizedReferencesNeverProduceAClick()
    {
        var black = new byte[10 * 10 * 4]; var white = Enumerable.Repeat((byte)255, 4 * 4 * 4).ToArray();
        Assert.Null(WorkflowImageMatchPolicy.FindUnique(black, 10, 10, white, 4, 4));
        Assert.Null(WorkflowImageMatchPolicy.FindUnique(black, 10, 10, white, 20, 20));
        using var stop = new CancellationTokenSource(); stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => WorkflowImageMatchPolicy.FindUnique(black, 10, 10, white, 4, 4, stop.Token));
    }
}
