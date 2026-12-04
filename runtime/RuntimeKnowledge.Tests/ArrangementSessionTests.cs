using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Services;
using Xunit;

namespace RuntimeKnowledge.Tests;

// B24, B30, R53: what the explorer's arrangement session says about an opened arrangement's entities and focus.
public sealed class ArrangementSessionTests
{
    private const string Changed = "This arrangement's entities have changed since it was saved.";
    private static readonly PublishedKey Hub = new("fixture/ecommerce", "concept", "https://example.test/ecommerce#Hub");

    [Theory]
    [InlineData(true, 2, Changed + " 2 saved entities are no longer available.")]
    [InlineData(true, 1, Changed + " 1 saved entity is no longer available.")]
    [InlineData(true, 0, Changed)]
    [InlineData(false, 0, null)]
    public void ALastPageDescribesTheChangeSinceTheSave(bool changed, int unavailable, string? expected) =>
        Assert.Equal(expected, ArrangementSession.DescribeChange(new ArrangementChange(changed, unavailable)));

    [Fact]
    public void APageWithoutAChangeSaysNothing() => Assert.Null(ArrangementSession.DescribeChange(null));

    [Fact]
    public void TheChangeNoticeStaysUntilItIsForgotten()
    {
        var session = new ArrangementSession();

        session.SayChanges(new ArrangementChange(true, 3));
        Assert.Equal($"{Changed} 3 saved entities are no longer available.", session.ChangeNotice);
        session.ForgetChanges();

        Assert.Null(session.ChangeNotice);
    }

    [Fact]
    public void AnUnavailableFocusIsKeptUntilAGraphIsDrawnAgain()
    {
        var session = new ArrangementSession();

        session.FocusUnavailable(Hub, "outgoing");
        Assert.Equal((Hub, "outgoing"), session.UnavailableFocus);
        session.ForgetUnavailableFocus();

        Assert.Null(session.UnavailableFocus);
    }
}
