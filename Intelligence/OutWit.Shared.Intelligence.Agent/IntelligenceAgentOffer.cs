using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools.Interfaces;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The tools the model is offered, fixed when the session opens: every request of the session names the same tools, in
    /// the order of their names. The models that hold their thinking to what came before it refuse a request whose tools
    /// changed, and what a service cached of a conversation begins with them. A tool that cannot be used at the moment is
    /// still offered, and its call is answered so; a tool registered later waits for the next session.
    /// </summary>
    internal sealed class IntelligenceAgentOffer
    {
        #region Fields

        private readonly IIntelligenceToolRegistry m_registry;

        private readonly IntelligenceAgentSessionOptions m_options;

        private readonly HashSet<string> m_names;

        #endregion

        #region Constructors

        public IntelligenceAgentOffer(IIntelligenceToolRegistry registry, IntelligenceAgentSessionOptions options)
        {
            m_registry = registry;
            m_options = options;
            var tools = registry.Snapshot().Tools
                .Where(tool => options.Offers?.Invoke(tool) ?? true)
                .Select(tool => new IntelligenceToolDeclaration { Name = tool.Definition.Name, Description = tool.Definition.Description, InputSchema = tool.Definition.InputSchema })
                .ToList();
            if (options.Questions is not null)
            {
                if (tools.Any(tool => IsQuestion(tool.Name)))
                    throw new ArgumentException($"the session asks the person with its own tool '{IntelligenceQuestion.TOOL_NAME}', and the application offers one of that name", nameof(options));

                tools.Add(IntelligenceAgentQuestions.Tool);
            }

            Tools = tools.OrderBy(tool => tool.Name, StringComparer.Ordinal).ToArray();
            m_names = Tools.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
        }

        #endregion

        #region Functions

        /// <summary>
        /// Why a call of a tool cannot go to the host's dispatcher now.
        /// </summary>
        /// <param name="name">The tool the model named.</param>
        /// <returns>Why, for the model to read; null when it can.</returns>
        public string? WhyNot(string name)
        {
            if (!m_names.Contains(name))
                return $"there is no tool '{name}' among those offered";

            if (IsQuestion(name))
                return null;

            if (m_registry.Snapshot().Find(name) is not { } tool)
                return $"the tool '{name}' is no longer here";

            return m_options.Offers?.Invoke(tool) ?? true ? null : $"the tool '{name}' cannot be used at the moment";
        }

        /// <summary>
        /// Whether a call is the session's own question to the person, and not one for the host's dispatcher.
        /// </summary>
        /// <param name="name">The tool the model named.</param>
        /// <returns>True when it is.</returns>
        public bool IsQuestion(string name)
        {
            return m_options.Questions is not null && string.Equals(name, IntelligenceQuestion.TOOL_NAME, StringComparison.Ordinal);
        }

        /// <summary>
        /// The limit a tool sets its calls, which is not the turn's.
        /// </summary>
        /// <param name="name">The tool.</param>
        /// <returns>The limit; null when it sets none.</returns>
        public TimeSpan? LimitOf(string name)
        {
            return m_registry.Snapshot().Find(name)?.Definition.MaximumTime;
        }

        #endregion

        #region Properties

        /// <summary>
        /// The tools, in the order of their names.
        /// </summary>
        public IReadOnlyList<IntelligenceToolDeclaration> Tools { get; }

        #endregion
    }
}
