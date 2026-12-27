using System;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools.Interfaces
{
    /// <summary>
    /// The tools an application offers, contributed by their owners: a host service, independent of any model, protocol
    /// or user interface. Every front lists the same catalog and every call goes through one dispatcher over it.
    /// </summary>
    public interface IIntelligenceToolRegistry
    {
        /// <summary>
        /// Raised after a tool was registered or retired, on the thread that did it: <see cref="Snapshot"/> gives the tools
        /// there are now. For a front that lists them, which returns at once. A registry of a host's own that does not raise it
        /// leaves such a front with the list it read.
        /// </summary>
        event EventHandler? Changed
        {
            add { }
            remove { }
        }

        /// <summary>
        /// Registers a tool.
        /// </summary>
        /// <param name="contribution">The tool and its handler.</param>
        /// <returns>The lease: disposing it retires the tool.</returns>
        /// <exception cref="ArgumentException">The definition has a problem (<see cref="IntelligenceToolDefinition.Problem"/>).</exception>
        /// <exception cref="IntelligenceToolSchemaException">A schema of the tool cannot be held.</exception>
        /// <exception cref="IntelligenceToolCollisionException">A registered tool has the name.</exception>
        IDisposable Register(IntelligenceToolContribution contribution);

        /// <summary>
        /// The registered tools now.
        /// </summary>
        /// <returns>The catalog; it never changes.</returns>
        IntelligenceToolCatalog Snapshot();
    }
}
