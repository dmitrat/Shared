using OutWit.Shared.Intelligence.Tools;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Tests.Fakes;

/// <summary>
/// A registry that knows how many listen to it.
/// </summary>
public sealed class CountedRegistry : IIntelligenceToolRegistry
{
    #region Fields

    private readonly IntelligenceToolRegistry m_registry = new();

    private int m_listeners;

    #endregion

    #region IIntelligenceToolRegistry

    public event EventHandler? Changed
    {
        add
        {
            m_registry.Changed += value;
            Interlocked.Increment(ref m_listeners);
        }
        remove
        {
            m_registry.Changed -= value;
            Interlocked.Decrement(ref m_listeners);
        }
    }

    public IDisposable Register(IntelligenceToolContribution contribution)
    {
        return m_registry.Register(contribution);
    }

    public IntelligenceToolCatalog Snapshot()
    {
        return m_registry.Snapshot();
    }

    #endregion

    #region Properties

    public int Listeners => Volatile.Read(ref m_listeners);

    #endregion
}
