using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Services;
using Xunit;

namespace RuntimeKnowledge.Tests;

public class LayoutMemoryTests
{
    private static readonly PublishedKey A = new("fixture/x", "node", "urn:a");
    private static readonly PublishedKey B = A with { Identifier = "urn:b" };

    [Fact]
    public void HoldReplaceResetAndUndo()
    {
        var memory = new LayoutMemory();
        var changes = 0;
        memory.Changed += () => changes++;
        memory.Hold([(A, new HeldPoint(1, 2)), (B, new HeldPoint(3, 4))]);
        memory.Hold([(A, new HeldPoint(5, 6))]);
        Assert.Equal(new HeldPoint(5, 6), memory.Held[A]);
        Assert.Equal(2, memory.Revision);
        memory.Replace([(B, new HeldPoint(7, 8))]);
        Assert.False(memory.Held.ContainsKey(A));
        memory.Reset();
        Assert.Empty(memory.Held);
        Assert.True(memory.CanUndoReset);
        memory.Reset();                       // a second reset keeps the first snapshot
        memory.UndoReset();
        Assert.Equal(new HeldPoint(7, 8), memory.Held[B]);
        Assert.False(memory.CanUndoReset);
        memory.Reset();
        memory.ForgetUndo();
        Assert.False(memory.CanUndoReset);
        Assert.Equal(6, changes);
    }
}
