using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Web.Services;

/// <summary>
/// The arrangement the explorer opened, for the life of one explorer page, so later controls know what is open.
/// Created with <c>new</c> by the page, like <see cref="LayoutMemory"/>; deliberately not registered in dependency injection.
/// </summary>
public sealed class ArrangementSession
{
    public ArrangementRecord? Open { get; private set; }

    public void Opened(ArrangementRecord record) => Open = record;
}
